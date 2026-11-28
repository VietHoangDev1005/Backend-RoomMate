using System.Net;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Enums;

namespace RoomMate.Application.Services;

/// <summary>
/// Email gửi mã OTP (đăng ký hoặc đặt lại mật khẩu), tiếng Anh. HTML dựng bằng bảng + style inline (Gmail, Outlook, Apple Mail không đọc CSS ngoài),
/// có khối riêng cho Outlook, dòng xem trước (preheader) và bản chữ thuần cho trình đọc không hỗ trợ HTML.
/// Màu sắc là giá trị tạm, chưa có bộ nhận diện thương hiệu chính thức.
/// </summary>
public static class OtpEmailTemplate
{
    /// <param name="purpose">OtpPurpose.Register, ResetPassword hoặc ChangeEmail.</param>
    public static EmailMessage Build(string toEmail, string fullName, string code, int validitySeconds, string purpose = OtpPurpose.Register)
    {
        var minutes = Math.Max(1, validitySeconds / 60);
        var expiry = minutes == 1 ? "1 minute" : $"{minutes} minutes";
        var (subject, title, intro, codeLabel, ignore, reason, action) = purpose switch
        {
            OtpPurpose.ResetPassword => (
                $"{code} is your RoomMate password reset code",
                "Reset your password",
                "We received a request to reset the password for your RoomMate account. Use the code below to set a new password.",
                "Your password reset code",
                "Didn't request a password reset? You can safely ignore this email. Your password will not change.",
                "a password reset was requested for your RoomMate account",
                "reset your password"),
            OtpPurpose.ChangeEmail => (
                $"{code} is your RoomMate email confirmation code",
                "Confirm your new email address",
                "You asked to use this address as the new email for your RoomMate account. Use the code below to confirm the change.",
                "Your confirmation code",
                "Didn't request this change? You can safely ignore this email. The account email will not change.",
                "it was entered as the new email address of a RoomMate account",
                "confirm your new email address"),
            _ => (
                $"{code} is your RoomMate verification code",
                "Verify your email address",
                "Thanks for signing up for RoomMate. Use the verification code below to finish creating your account.",
                "Your verification code",
                "Didn't sign up? You can safely ignore this email. No account will be activated without this code.",
                "it was used to sign up for RoomMate",
                "verify your email address"),
        };
        var preheader = $"Use {code} to {action}. This code expires in {expiry}.";

        var text = $"""
            {title}

            Hi {fullName},

            {intro}

            {code}

            This code expires in {expiry}. If it expires, tap "Resend code" in the RoomMate app to get a new one.

            Keep this code private. RoomMate will never ask you for this code by phone, email or chat.

            {ignore}

            The RoomMate Team

            ---
            This automated message was sent to {toEmail} because {reason}. Please do not reply.
            """.ReplaceLineEndings("\n");

        var h = (string s) => WebUtility.HtmlEncode(s);
        const string font = "-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif";
        const string mono = "'SF Mono',SFMono-Regular,Menlo,Consolas,'Courier New',monospace";

        var html = $$"""
            <!DOCTYPE html>
            <html lang="en" xmlns="http://www.w3.org/1999/xhtml">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <meta http-equiv="X-UA-Compatible" content="IE=edge">
              <meta name="color-scheme" content="light">
              <meta name="supported-color-schemes" content="light">
              <meta name="x-apple-disable-message-reformatting">
              <title>{{h(subject)}}</title>
              <style>
                @media only screen and (max-width: 600px) {
                  .rm-shell { padding: 16px 8px !important; }
                  .rm-pad { padding-left: 24px !important; padding-right: 24px !important; }
                  .rm-code { font-size: 32px !important; letter-spacing: 8px !important; }
                }
              </style>
            </head>
            <body style="margin:0;padding:0;background-color:#f3f4f6;-webkit-text-size-adjust:100%;-ms-text-size-adjust:100%;">
              <div style="display:none;max-height:0;max-width:0;overflow:hidden;opacity:0;mso-hide:all;font-size:1px;line-height:1px;color:#f3f4f6;">
                {{h(preheader)}}&#8199;&#847;&#8199;&#847;&#8199;&#847;&#8199;&#847;&#8199;&#847;&#8199;&#847;&#8199;&#847;&#8199;&#847;&#8199;&#847;&#8199;&#847;&#8199;&#847;&#8199;&#847;
              </div>
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="#f3f4f6" style="background-color:#f3f4f6;">
                <tr>
                  <td align="center" class="rm-shell" style="padding:40px 16px;">
                    <!--[if mso]><table role="presentation" width="560" cellpadding="0" cellspacing="0" border="0"><tr><td><![endif]-->
                    <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="max-width:560px;">

                      <!-- Brand -->
                      <tr>
                        <td align="left" style="padding:0 4px 20px 4px;">
                          <table role="presentation" cellpadding="0" cellspacing="0" border="0">
                            <tr>
                              <td width="36" height="36" align="center" valign="middle" bgcolor="#1d4ed8" style="width:36px;height:36px;background-color:#1d4ed8;border-radius:9px;font-family:{{font}};font-size:18px;font-weight:700;color:#ffffff;">R</td>
                              <td style="padding-left:10px;font-family:{{font}};font-size:20px;font-weight:700;color:#111827;letter-spacing:-0.2px;">RoomMate</td>
                            </tr>
                          </table>
                        </td>
                      </tr>

                      <!-- Card -->
                      <tr>
                        <td bgcolor="#ffffff" style="background-color:#ffffff;border:1px solid #e5e7eb;border-radius:12px;">
                          <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0">
                            <tr>
                              <td height="4" bgcolor="#1d4ed8" style="height:4px;line-height:4px;font-size:4px;background-color:#1d4ed8;border-radius:12px 12px 0 0;">&nbsp;</td>
                            </tr>
                            <tr>
                              <td class="rm-pad" style="padding:36px 40px 8px 40px;font-family:{{font}};">
                                <h1 style="margin:0 0 20px 0;font-size:22px;line-height:30px;font-weight:700;color:#111827;">{{h(title)}}</h1>
                                <p style="margin:0 0 12px 0;font-size:15px;line-height:24px;color:#374151;">Hi {{h(fullName)}},</p>
                                <p style="margin:0;font-size:15px;line-height:24px;color:#374151;">{{h(intro)}}</p>
                              </td>
                            </tr>

                            <!-- Code -->
                            <tr>
                              <td class="rm-pad" align="center" style="padding:28px 40px 8px 40px;">
                                <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="#eff6ff" style="background-color:#eff6ff;border:1px solid #bfdbfe;border-radius:10px;">
                                  <tr>
                                    <td align="center" style="padding:22px 16px 6px 16px;font-family:{{font}};font-size:12px;line-height:16px;font-weight:600;letter-spacing:1.2px;text-transform:uppercase;color:#1e40af;">{{h(codeLabel)}}</td>
                                  </tr>
                                  <tr>
                                    <td align="center" class="rm-code" style="padding:4px 16px 22px 16px;font-family:{{mono}};font-size:38px;line-height:46px;font-weight:700;letter-spacing:12px;color:#1e3a8a;">{{h(code)}}</td>
                                  </tr>
                                </table>
                              </td>
                            </tr>
                            <tr>
                              <td class="rm-pad" align="center" style="padding:8px 40px 0 40px;font-family:{{font}};font-size:13px;line-height:20px;color:#6b7280;">
                                This code expires in <strong style="color:#111827;">{{h(expiry)}}</strong>.
                              </td>
                            </tr>

                            <tr>
                              <td class="rm-pad" style="padding:24px 40px 0 40px;font-family:{{font}};">
                                <p style="margin:0;font-size:15px;line-height:24px;color:#374151;">Enter this code in the RoomMate app or website. If it expires, tap <strong style="color:#111827;">Resend code</strong> to get a new one.</p>
                              </td>
                            </tr>

                            <!-- Security notice -->
                            <tr>
                              <td class="rm-pad" style="padding:24px 40px 0 40px;">
                                <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="#fffbeb" style="background-color:#fffbeb;border-left:4px solid #f59e0b;border-radius:6px;">
                                  <tr>
                                    <td style="padding:14px 16px;font-family:{{font}};font-size:14px;line-height:21px;color:#92400e;">
                                      <strong>Keep this code private.</strong> RoomMate will never ask you for this code by phone, email or chat.
                                    </td>
                                  </tr>
                                </table>
                              </td>
                            </tr>

                            <tr>
                              <td class="rm-pad" style="padding:24px 40px 36px 40px;font-family:{{font}};">
                                <p style="margin:0 0 24px 0;font-size:14px;line-height:22px;color:#6b7280;">{{h(ignore)}}</p>
                                <p style="margin:0;font-size:15px;line-height:24px;color:#374151;">Best regards,<br><strong style="color:#111827;">The RoomMate Team</strong></p>
                              </td>
                            </tr>
                          </table>
                        </td>
                      </tr>

                      <!-- Footer -->
                      <tr>
                        <td align="center" style="padding:24px 24px 0 24px;font-family:{{font}};font-size:12px;line-height:18px;color:#9ca3af;">
                          This automated message was sent to <span style="color:#6b7280;">{{h(toEmail)}}</span> because {{h(reason)}}.<br>
                          Please do not reply to this email.
                        </td>
                      </tr>
                      <tr>
                        <td align="center" style="padding:12px 24px 0 24px;font-family:{{font}};font-size:12px;line-height:18px;color:#9ca3af;">
                          RoomMate &middot; Find your place near campus
                        </td>
                      </tr>
                    </table>
                    <!--[if mso]></td></tr></table><![endif]-->
                  </td>
                </tr>
              </table>
            </body>
            </html>
            """;

        return new EmailMessage(toEmail, fullName, subject, html, text);
    }
}
