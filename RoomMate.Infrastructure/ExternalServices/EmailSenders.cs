using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Settings;

namespace RoomMate.Infrastructure.ExternalServices;

/// <summary>Gửi email qua máy chủ SMTP bằng MailKit (mục 2.2 của SRS). Lỗi được ném ra để service báo người dùng thử lại.</summary>
public sealed class SmtpEmailSender(IOptions<SmtpSettings> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly SmtpSettings _smtp = options.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(_smtp.SenderName, _smtp.SenderEmail));
        mime.To.Add(new MailboxAddress(message.ToName, message.ToEmail));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();

        using var client = new SmtpClient { Timeout = _smtp.TimeoutSeconds * 1000 };
        try
        {
            var security = !_smtp.EnableSsl ? SecureSocketOptions.None
                : _smtp.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
            await client.ConnectAsync(_smtp.Server, _smtp.Port, security, ct);
            // App password của Gmail hiển thị theo nhóm 4 ký tự có dấu cách; bỏ dấu cách trước khi đăng nhập.
            await client.AuthenticateAsync(_smtp.Username, _smtp.Password.Replace(" ", ""), ct);
            await client.SendAsync(new SendRequest(mime), ct);
            await client.DisconnectAsync(true, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // NFR-13: không ghi nội dung email (có mã OTP) vào log.
            logger.LogWarning(ex, "SMTP send to {Server}:{Port} failed", _smtp.Server, _smtp.Port);
            throw;
        }
    }
}

/// <summary>
/// Dùng khi chưa cấu hình SMTP (môi trường phát triển, mục 14.2 của SRS): ghi email ra log thay vì gửi.
/// Không bao giờ dùng ở môi trường production vì log chứa mã OTP.
/// </summary>
public sealed class LogEmailSender(ILogger<LogEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        logger.LogWarning("[DEV EMAIL] To: {To} | Subject: {Subject}\n{Body}", message.ToEmail, message.Subject, message.TextBody);
        return Task.CompletedTask;
    }
}
