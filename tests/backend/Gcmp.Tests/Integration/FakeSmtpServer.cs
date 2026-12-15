using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MimeKit;

namespace Gcmp.Tests.Integration;

/// <summary>
/// A minimal SMTP server on a loopback port (no TLS) that records the messages it receives, so the real MailKit
/// sender can be tested end to end without delivering anything.
/// </summary>
public sealed class FakeSmtpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    public FakeSmtpServer(string userName = "mailer", string password = "Pw-7f3a91c2")
    {
        UserName = userName;
        Password = password;
        _listener.Start();
        _loop = AcceptAsync();
    }

    public string UserName { get; }
    public string Password { get; }
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public ConcurrentQueue<(string From, List<string> To, MimeMessage Message)> Received { get; } = new();
    public int Logins { get; private set; }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception) { return; }
            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using var _ = client;
        var stream = client.GetStream();
        using var reader = new StreamReader(stream, new UTF8Encoding(false));
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 fake-smtp ready");
        string from = "";
        var to = new List<string>();
        var authenticated = false;
        while (await reader.ReadLineAsync() is { } line)
        {
            var command = line.ToUpperInvariant();
            if (command.StartsWith("EHLO"))
            {
                await writer.WriteLineAsync("250-fake-smtp");
                await writer.WriteLineAsync("250-AUTH PLAIN");
                await writer.WriteLineAsync("250-8BITMIME");
                await writer.WriteLineAsync("250 SMTPUTF8");
            }
            else if (command.StartsWith("HELO")) await writer.WriteLineAsync("250 fake-smtp");
            else if (command.StartsWith("AUTH PLAIN"))
            {
                var payload = line.Length > 11 ? line[11..].Trim() : null;
                if (payload is null)
                {
                    await writer.WriteLineAsync("334 ");
                    payload = await reader.ReadLineAsync() ?? "";
                }
                var parts = Encoding.UTF8.GetString(Convert.FromBase64String(payload)).Split('\0');
                authenticated = parts.Length == 3 && parts[1] == UserName && parts[2] == Password;
                if (authenticated) Logins++;
                await writer.WriteLineAsync(authenticated ? "235 2.7.0 Authentication successful" : "535 5.7.8 Username and Password not accepted");
            }
            else if (command.StartsWith("MAIL FROM:"))
            {
                if (!authenticated) { await writer.WriteLineAsync("530 5.7.0 Authentication required"); continue; }
                from = Address(line);
                to.Clear();
                await writer.WriteLineAsync("250 OK");
            }
            else if (command.StartsWith("RCPT TO:"))
            {
                to.Add(Address(line));
                await writer.WriteLineAsync("250 OK");
            }
            else if (command == "DATA")
            {
                await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");
                var data = new StringBuilder();
                while (await reader.ReadLineAsync() is { } dataLine && dataLine != ".")
                    data.Append(dataLine.StartsWith("..") ? dataLine[1..] : dataLine).Append("\r\n");
                var message = await MimeMessage.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes(data.ToString())));
                Received.Enqueue((from, [.. to], message));
                await writer.WriteLineAsync("250 OK queued");
            }
            else if (command is "NOOP" or "RSET") await writer.WriteLineAsync("250 OK");
            else if (command == "QUIT")
            {
                await writer.WriteLineAsync("221 Bye");
                break;
            }
            else await writer.WriteLineAsync("502 Command not implemented");
        }
    }

    private static string Address(string line)
    {
        var start = line.IndexOf('<');
        var end = line.IndexOf('>');
        return start >= 0 && end > start ? line[(start + 1)..end] : line[(line.IndexOf(':') + 1)..].Trim();
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try { await _loop; } catch (OperationCanceledException) { }
    }
}
