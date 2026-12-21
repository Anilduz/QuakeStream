using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace QuakeStream.Web.Services.Mail;

/// <summary>One message. <paramref name="UnsubscribeUrl"/> adds List-Unsubscribe headers (RFC 2369, RFC 8058).</summary>
public sealed record OutgoingMail(string To, string Subject, string Text, string Html, string? UnsubscribeUrl = null);

/// <summary>Sends mail; replaced by a fake in tests.</summary>
public interface IMailSender
{
    bool IsConfigured { get; }

    /// <summary>
    /// Sends <paramref name="mails"/> and returns how many were accepted. Throws when the server
    /// cannot be reached or refuses the login; a refused recipient only counts as not sent.
    /// </summary>
    Task<int> SendAsync(IReadOnlyList<OutgoingMail> mails, CancellationToken ct = default);
}

/// <summary>SMTP through MailKit. No protocol log is attached, so credentials and addresses are never logged.</summary>
public sealed partial class SmtpMailSender(MailSettingsStore settings, TimeProvider time, ILogger<SmtpMailSender> logger) : IMailSender
{
    /// <summary>Messages per connection; shared hosting SMTP servers often cap this.</summary>
    private const int BatchSize = 50;

    public bool IsConfigured => settings.Current.Ready;

    public async Task<int> SendAsync(IReadOnlyList<OutgoingMail> mails, CancellationToken ct = default)
    {
        var s = settings.Current;
        if (!s.Ready)
        {
            throw new InvalidOperationException("SMTP is not configured.");
        }

        var sent = 0;
        foreach (var batch in mails.Chunk(BatchSize))
        {
            var (ok, failed) = (0, 0);
            string? error = null;
            try
            {
                using var client = new SmtpClient { Timeout = 30_000 };
                await client.ConnectAsync(s.Host!, s.Port, Option(s.Security), ct);
                if (!string.IsNullOrEmpty(s.Username))
                {
                    await client.AuthenticateAsync(s.Username, s.Password ?? "", ct);
                }

                foreach (var mail in batch)
                {
                    try
                    {
                        await client.SendAsync(new SendRequest(Build(s, mail)), ct);
                        ok++;
                    }
                    catch (Exception ex) when (ex is SmtpCommandException or ParseException or FormatException)
                    {
                        // A refused recipient must not stop the rest of the batch.
                        failed++;
                        error = Describe(ex);
                    }
                }

                await client.DisconnectAsync(true, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed += batch.Length - ok;
                error = Describe(ex);
                settings.Record(ok, failed, time.GetUtcNow(), error);
                LogFailed(error);
                throw;
            }
            finally
            {
                sent += ok;
            }

            settings.Record(ok, failed, time.GetUtcNow(), error);
            if (error is not null)
            {
                LogFailed(error);
            }
        }

        return sent;
    }

    private static MimeMessage Build(MailSettings s, OutgoingMail mail)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(s.FromName ?? "", s.FromAddress!));
        message.To.Add(MailboxAddress.Parse(mail.To));
        message.Subject = mail.Subject;
        message.Headers.Add("Auto-Submitted", "auto-generated");
        if (mail.UnsubscribeUrl is { } url)
        {
            message.Headers.Add("List-Unsubscribe", $"<{url}>");
            message.Headers.Add("List-Unsubscribe-Post", "List-Unsubscribe=One-Click");
        }

        message.Body = new BodyBuilder { TextBody = mail.Text, HtmlBody = mail.Html }.ToMessageBody();
        return message;
    }

    private static SecureSocketOptions Option(string security) => security switch
    {
        MailSecurity.StartTls => SecureSocketOptions.StartTls,
        MailSecurity.Ssl => SecureSocketOptions.SslOnConnect,
        MailSecurity.None => SecureSocketOptions.None,
        _ => SecureSocketOptions.Auto,
    };

    /// <summary>Error type and the server's status code; server replies may quote addresses, so no text.</summary>
    public static string Describe(Exception ex) => ex switch
    {
        SmtpCommandException c => $"{nameof(SmtpCommandException)} {(int)c.StatusCode}",
        AuthenticationException => "AuthenticationException (kullanıcı adı veya şifre)",
        SslHandshakeException => "SslHandshakeException (SSL ayarı)",
        System.Net.Sockets.SocketException so => $"SocketException {so.SocketErrorCode}",
        _ => ex.GetType().Name,
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mail: sending failed ({Error})")]
    private partial void LogFailed(string error);
}
