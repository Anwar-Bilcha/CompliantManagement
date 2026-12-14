using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Gcmp.Application.Abstractions;
using Gcmp.SharedKernel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Gcmp.Infrastructure.Export;

/// <summary>
/// Server-side PDF (QuestPDF) and genuine XLSX (ClosedXML) generation for listings and reports.
/// Exports always contain exactly the rows the caller is permitted to see.
/// </summary>
public sealed partial class ExportService : IExportService
{
    // Bundled open-licensed fonts (SIL OFL): Latin first, then Ethiopic. Registered at start-up so PDFs render identically on every server.
    private static readonly string[] FontFamilies = ["Noto Sans", "Noto Sans Ethiopic"];

    public static void RegisterBundledFonts(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var file in Directory.EnumerateFiles(directory, "*.ttf"))
        {
            using var stream = File.OpenRead(file);
            QuestPDF.Drawing.FontManager.RegisterFontFromStream(stream);
        }
    }

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex NonWord();

    public ExportFile Export(ExportDocument document, string format)
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        var baseName = NonWord().Replace(document.Title, "-").Trim('-');
        if (baseName.Length == 0) baseName = "export";
        return format switch
        {
            "xlsx" => new ExportFile(Xlsx(document), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{baseName}-{stamp}.xlsx"),
            "pdf" => new ExportFile(Pdf(document), "application/pdf", $"{baseName}-{stamp}.pdf"),
            _ => throw new BusinessRuleException("export.format", "Supported export formats are pdf and xlsx.")
        };
    }

    private static byte[] Xlsx(ExportDocument d)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(SheetName(d.Title));
        sheet.Cell(1, 1).Value = d.Institution;
        sheet.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(13);
        sheet.Cell(2, 1).Value = d.Title;
        sheet.Cell(2, 1).Style.Font.SetBold().Font.SetFontSize(12);
        var row = 3;
        foreach (var (label, value) in d.Metadata)
        {
            sheet.Cell(row, 1).Value = label;
            sheet.Cell(row, 1).Style.Font.SetFontColor(XLColor.Gray);
            sheet.Cell(row, 2).Value = value;
            row++;
        }
        row++;
        var headerRow = row;
        for (var c = 0; c < d.Columns.Count; c++)
        {
            var cell = sheet.Cell(headerRow, c + 1);
            cell.Value = d.Columns[c].Header;
            cell.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E8EEF5")).Border.SetBottomBorder(XLBorderStyleValues.Thin);
        }
        foreach (var values in d.Rows)
        {
            row++;
            for (var c = 0; c < d.Columns.Count; c++)
            {
                var cell = sheet.Cell(row, c + 1);
                var value = c < values.Length ? values[c] : null;
                switch (value)
                {
                    case null: break;
                    case int or long or decimal or double or float:
                        var number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                        cell.Value = d.Columns[c].Type == "percent" ? number / 100 : number;
                        if (d.Columns[c].Type == "percent") cell.Style.NumberFormat.Format = "0.0%";
                        break;
                    case DateTimeOffset dto:
                        cell.Value = dto.UtcDateTime;
                        cell.Style.DateFormat.Format = "yyyy-mm-dd hh:mm";
                        break;
                    case bool b: cell.Value = b; break;
                    default: cell.Value = value.ToString(); break;
                }
            }
        }
        if (d.Rows.Count > 0) sheet.Range(headerRow, 1, row, d.Columns.Count).SetAutoFilter();
        sheet.SheetView.FreezeRows(headerRow);
        sheet.Columns(1, d.Columns.Count).AdjustToContents(headerRow, row, 10, 60);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static string SheetName(string title)
    {
        var cleaned = Regex.Replace(title, @"[\[\]\*\?/\\:]", " ").Trim();
        return cleaned.Length == 0 ? "Export" : cleaned.Length > 31 ? cleaned[..31] : cleaned;
    }

    private static byte[] Pdf(ExportDocument d)
    {
        var landscape = d.Columns.Count > 6;
        return Document.Create(container => container.Page(page =>
        {
            page.Size(landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(28);
            page.DefaultTextStyle(t => t.FontSize(8.5f).FontFamily(FontFamilies));
            page.Header().Column(col =>
            {
                col.Item().Text(d.Institution).FontSize(12).SemiBold();
                col.Item().Text(d.Title).FontSize(11);
                col.Item().PaddingTop(2).Text(string.Join("   ·   ", d.Metadata.Select(m => $"{m.Label}: {m.Value}"))).FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                col.Item().PaddingVertical(6).LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten1);
            });
            page.Content().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    foreach (var column in d.Columns) cols.RelativeColumn(column.Type is "number" or "percent" or "date" ? 1 : 2);
                });
                table.Header(header =>
                {
                    foreach (var column in d.Columns)
                        header.Cell().Background("#E8EEF5").Padding(4).Text(column.Header).SemiBold();
                });
                var index = 0;
                foreach (var values in d.Rows)
                {
                    string background = index++ % 2 == 0 ? "#FFFFFF" : "#F7F9FB";
                    for (var c = 0; c < d.Columns.Count; c++)
                    {
                        var value = c < values.Length ? values[c] : null;
                        var text = value switch
                        {
                            null => "",
                            DateTimeOffset dto => dto.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                            decimal or double or float when d.Columns[c].Type == "percent" => $"{Convert.ToDouble(value, CultureInfo.InvariantCulture):0.0}%",
                            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                            _ => value.ToString() ?? ""
                        };
                        var cell = table.Cell().Background(background).BorderBottom(0.25f).BorderColor(Colors.Grey.Lighten2).Padding(4);
                        if (d.Columns[c].Type is "number" or "percent") cell.AlignRight().Text(text);
                        else cell.Text(text);
                    }
                }
            });
            page.Footer().Row(r =>
            {
                r.RelativeItem().Text(d.Institution).FontSize(7).FontColor(Colors.Grey.Darken1);
                r.RelativeItem().AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(7).FontColor(Colors.Grey.Darken1));
                    t.CurrentPageNumber();
                    t.Span(" / ");
                    t.TotalPages();
                });
            });
        })).GeneratePdf();
    }
}
