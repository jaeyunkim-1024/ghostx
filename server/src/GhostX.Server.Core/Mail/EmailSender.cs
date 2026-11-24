using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace GhostX.Server.Core.Mail;

/// <summary>인증 메일 발송. Gmail 설정이 있으면 SMTP, 없으면 개발 모드(콘솔 출력).</summary>
public interface IEmailSender
{
    Task SendVerificationCodeAsync(string to, string code, CancellationToken ct = default);
}

/// <summary>
/// Gmail SMTP (smtp.gmail.com:587 STARTTLS, 앱 비밀번호). 설계 06 §4-7: 앱 비밀번호는 서버 환경변수에만.
/// 설정: Mail:GmailUser / Mail:GmailAppPassword (환경변수 Mail__GmailUser / Mail__GmailAppPassword)
/// </summary>
public sealed class GmailSmtpSender : IEmailSender
{
    readonly string _user, _appPassword;
    readonly ILogger<GmailSmtpSender> _log;

    public GmailSmtpSender(string user, string appPassword, ILogger<GmailSmtpSender> log)
    {
        _user = user; _appPassword = appPassword.Replace(" ", ""); _log = log;
    }

    public async Task SendVerificationCodeAsync(string to, string code, CancellationToken ct = default)
    {
        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress("GhostX", _user));
        msg.To.Add(MailboxAddress.Parse(to));
        msg.Subject = $"[GhostX] 가입 인증 코드 {code}";
        msg.Body = new TextPart("plain")
        {
            Text = $"GhostX 가입 인증 코드: {code}\n\n10분 안에 입력해 주세요. 직접 요청하지 않았다면 이 메일은 무시하면 됩니다.",
        };

        using var smtp = new SmtpClient();
        await smtp.ConnectAsync("smtp.gmail.com", 587, SecureSocketOptions.StartTls, ct);
        await smtp.AuthenticateAsync(_user, _appPassword, ct);
        await smtp.SendAsync(msg, ct);
        await smtp.DisconnectAsync(true, ct);
        _log.LogInformation("인증 메일 발송: {To}", Mask(to));
    }

    static string Mask(string email)
    {
        var at = email.IndexOf('@');
        return at <= 1 ? "***" + email[Math.Max(0, at)..] : email[0] + "***" + email[at..];
    }
}

/// <summary>개발 모드: 메일 대신 서버 로그에 코드를 찍는다 (Gmail 설정이 비어 있을 때)</summary>
public sealed class ConsoleEmailSender : IEmailSender
{
    readonly ILogger<ConsoleEmailSender> _log;
    public ConsoleEmailSender(ILogger<ConsoleEmailSender> log) => _log = log;

    public Task SendVerificationCodeAsync(string to, string code, CancellationToken ct = default)
    {
        _log.LogWarning("[개발 모드] 메일 대신 출력 — {To} 인증 코드: {Code}", to, code);
        return Task.CompletedTask;
    }
}
