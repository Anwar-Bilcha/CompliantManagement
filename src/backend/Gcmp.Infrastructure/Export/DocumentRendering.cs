using Gcmp.Application.Abstractions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Gcmp.Infrastructure.Export;

/// <summary>Letters and receipts as PDF (QuestPDF), with the bundled Noto fonts so Ethiopic text renders on every server.</summary>
public sealed class DocumentRenderer : IDocumentRenderer
{
    private static readonly string[] FontFamilies = ["Noto Sans", "Noto Sans Ethiopic"];

    public byte[] Render(DocumentRenderModel m)
    {
        var primary = Color.FromHex(System.Text.RegularExpressions.Regex.IsMatch(m.PrimaryColor, "^#[0-9A-Fa-f]{6}$") ? m.PrimaryColor : "#1F4E79");
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.DefaultTextStyle(t => t.FontSize(10.5f).FontFamily(FontFamilies).LineHeight(1.35f));
            page.Header().Column(header =>
            {
                header.Item().Text(m.Institution).FontSize(15).SemiBold().FontColor(primary);
                header.Item().PaddingTop(2).LineHorizontal(1.2f).LineColor(primary);
                header.Item().PaddingTop(10).Text(m.Title).FontSize(17).SemiBold();
                header.Item().Text(m.IssuedLine).FontSize(9).FontColor(Colors.Grey.Darken1);
            });
            page.Content().PaddingVertical(14).Column(body =>
            {
                body.Spacing(12);
                foreach (var (heading, text) in m.Sections)
                    body.Item().Column(section =>
                    {
                        if (!string.IsNullOrWhiteSpace(heading)) section.Item().PaddingBottom(4).Text(heading).FontSize(12).SemiBold().FontColor(primary);
                        foreach (var paragraph in text.Replace("\r\n", "\n").Split("\n\n"))
                            section.Item().PaddingBottom(4).Text(paragraph);
                    });
                if (m.SignatureLabel is { Length: > 0 } signature)
                    body.Item().PaddingTop(28).Width(220).Column(sig =>
                    {
                        sig.Item().LineHorizontal(0.8f).LineColor(Colors.Grey.Darken2);
                        sig.Item().PaddingTop(3).Text(signature).FontSize(9.5f);
                    });
            });
            page.Footer().Column(footer =>
            {
                if (m.QrPng is not null || m.VerificationText is not null)
                    footer.Item().PaddingBottom(6).Row(row =>
                    {
                        if (m.QrPng is not null) row.ConstantItem(72).Height(72).Image(m.QrPng);
                        if (m.VerificationText is not null) row.RelativeItem().PaddingLeft(10).AlignMiddle().Text(m.VerificationText).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                    });
                footer.Item().Row(row =>
                {
                    row.RelativeItem().Text(m.Footer ?? "").FontSize(8.5f).FontColor(Colors.Grey.Darken1);
                    if (m.PageNumbers)
                        row.ConstantItem(60).AlignRight().Text(t =>
                        {
                            t.DefaultTextStyle(s => s.FontSize(8.5f).FontColor(Colors.Grey.Darken1));
                            t.CurrentPageNumber();
                            t.Span(" / ");
                            t.TotalPages();
                        });
                });
            });
        })).GeneratePdf();
    }
}

/// <summary>
/// Watermarked working copies of evidence. PDFs keep their pages: a watermark page made with QuestPDF is overlaid on every
/// page (QuestPDF document operations, qpdf). JPEG and PNG images are placed on a PDF page with the watermark.
/// Originals are never modified.
/// </summary>
public sealed class EvidenceWatermarker : IEvidenceWatermarker
{
    private static readonly string[] Fonts = ["Noto Sans", "Noto Sans Ethiopic"];

    public bool Supports(string contentType) => contentType is "application/pdf" or "image/jpeg" or "image/png";

    public byte[] Watermark(byte[] original, string contentType, string text) => contentType switch
    {
        "application/pdf" => WatermarkPdf(original, text),
        "image/jpeg" or "image/png" => ImageCopy(original, text),
        _ => throw new NotSupportedException(contentType)
    };

    private static byte[] WatermarkPdf(byte[] original, string text)
    {
        var folder = Directory.CreateTempSubdirectory("gcmp-copy-");
        try
        {
            var source = Path.Combine(folder.FullName, "original.pdf");
            var stamp = Path.Combine(folder.FullName, "watermark.pdf");
            var output = Path.Combine(folder.FullName, "copy.pdf");
            File.WriteAllBytes(source, original);
            Document.Create(doc => doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.PageColor(Colors.Transparent);
                page.DefaultTextStyle(t => t.FontFamily(Fonts));
                page.Content().AlignCenter().AlignMiddle().Rotate(-50).Text("COPY · " + text).FontSize(22).Bold().FontColor("#46C81E1E");
                page.Footer().PaddingHorizontal(20).PaddingBottom(8).Text(text).FontSize(8).FontColor(Colors.Red.Darken3);
            })).GeneratePdf(stamp);
            DocumentOperation.LoadFile(source)
                .OverlayFile(new DocumentOperation.LayerConfiguration { FilePath = stamp, TargetPages = "1-z", RepeatSourcePages = "1" })
                .Save(output);
            return File.ReadAllBytes(output);
        }
        finally
        {
            try { folder.Delete(recursive: true); } catch (IOException) { }
        }
    }

    private static byte[] ImageCopy(byte[] image, string text) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(1.5f, Unit.Centimetre);
        page.DefaultTextStyle(t => t.FontFamily(Fonts).FontSize(8));
        page.Content().Layers(layers =>
        {
            layers.PrimaryLayer().AlignCenter().AlignMiddle().Image(image).FitArea();
            layers.Layer().AlignCenter().AlignMiddle().Rotate(-45).Text("COPY · " + text).FontSize(24).Bold().FontColor("#46C81E1E");
        });
        page.Footer().Text(text).FontColor(Colors.Red.Darken3);
    })).GeneratePdf();
}
