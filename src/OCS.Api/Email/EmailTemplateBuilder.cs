using System.Globalization;
using System.Net;

namespace OCS.Api.Services;

public sealed record RenderedEmailContent(string HtmlBody, string PlainTextBody);

public static class EmailTemplateBuilder
{
    public const string BrandLogoContentId = "ocs-logo";
    private const string BrandLogoResourceName = "OCS.Api.Assets.Images.ocs-logo.png";

    private static readonly Lazy<byte[]> BrandLogoBytes = new(LoadBrandLogoBytes);

    public static byte[] GetBrandLogoBytes() => BrandLogoBytes.Value;

    public static RenderedEmailContent BuildActivationEmail(
        string code,
        int expiryMinutes,
        string? recipientName = null) =>
        BuildOtpEmail(
            code: code,
            expiryMinutes: expiryMinutes,
            recipientName: recipientName,
            pageTitle: "Mã xác thực kích hoạt tài khoản — OCS",
            preheader: $"Sử dụng mã xác thực OTP một lần để hoàn tất kích hoạt tài khoản OCS (hiệu lực {expiryMinutes.ToString(CultureInfo.InvariantCulture)} phút).",
            badgeLabel: "KÍCH HOẠT TÀI KHOẢN",
            heading: "Xác thực kích hoạt tài khoản",
            introText: "Cảm ơn bạn đã đăng ký tài khoản tại hệ thống ký gửi thời trang OCS. Vui lòng sử dụng mã OTP bên dưới để hoàn tất kích hoạt tài khoản:",
            securityNote: "Tuyệt đối không chia sẻ mã này cho bất kỳ ai (kể cả nhân viên OCS) để bảo vệ an toàn cho tài khoản của bạn.",
            ignoreNote: "Nếu bạn không thực hiện yêu cầu đăng ký này, bạn có thể yên tâm bỏ qua email này.");

    public static RenderedEmailContent BuildPasswordResetEmail(
        string code,
        int expiryMinutes,
        string? recipientName = null) =>
        BuildOtpEmail(
            code: code,
            expiryMinutes: expiryMinutes,
            recipientName: recipientName,
            pageTitle: "Mã đặt lại mật khẩu — OCS",
            preheader: $"Sử dụng mã xác thực OTP một lần để đặt lại mật khẩu tài khoản OCS (hiệu lực {expiryMinutes.ToString(CultureInfo.InvariantCulture)} phút).",
            badgeLabel: "ĐẶT LẠI MẬT KHẨU",
            heading: "Đặt lại mật khẩu tài khoản",
            introText: "Chúng tôi đã nhận được yêu cầu đặt lại mật khẩu cho tài khoản OCS của bạn. Vui lòng nhập mã OTP bên dưới để tiếp tục:",
            securityNote: "Tuyệt đối không chia sẻ mã này cho bất kỳ ai (kể cả nhân viên OCS) để bảo vệ an toàn cho tài khoản của bạn.",
            ignoreNote: "Nếu bạn không yêu cầu đặt lại mật khẩu, hãy bỏ qua email này; tài khoản của bạn vẫn được giữ an toàn.");

    private static RenderedEmailContent BuildOtpEmail(
        string code,
        int expiryMinutes,
        string? recipientName,
        string pageTitle,
        string preheader,
        string badgeLabel,
        string heading,
        string introText,
        string securityNote,
        string ignoreNote)
    {
        var expiryText = expiryMinutes.ToString(CultureInfo.InvariantCulture);
        var trimmedName = recipientName?.Trim();
        var greetingHtml = string.IsNullOrEmpty(trimmedName)
            ? "Xin chào,"
            : $"Xin chào <strong>{WebUtility.HtmlEncode(trimmedName)}</strong>,";
        var greetingText = string.IsNullOrEmpty(trimmedName)
            ? "Xin chào,"
            : $"Xin chào {trimmedName},";

        var encodedTitle = WebUtility.HtmlEncode(pageTitle);
        var encodedPreheader = WebUtility.HtmlEncode(preheader);
        var encodedBadge = WebUtility.HtmlEncode(badgeLabel);
        var encodedHeading = WebUtility.HtmlEncode(heading);
        var encodedIntro = WebUtility.HtmlEncode(introText);
        var encodedCode = WebUtility.HtmlEncode(code);
        var encodedSecurity = WebUtility.HtmlEncode(securityNote);
        var encodedIgnore = WebUtility.HtmlEncode(ignoreNote);

        // Keep hex palette values non-all-numeric so OTP extraction regexes (\b[0-9]{6}\b) only match {code}.
        var html = $$"""
            <!DOCTYPE html>
            <html lang="vi">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1.0" />
              <title>{{encodedTitle}}</title>
            </head>
            <body style="margin:0; padding:0; background-color:#FAF6F8; font-family:'Be Vietnam Pro', 'Segoe UI', Arial, sans-serif; color:#382F3E; -webkit-font-smoothing:antialiased;">
              <div style="display:none; max-height:0; overflow:hidden; opacity:0; mso-hide:all;">
                {{encodedPreheader}}
              </div>
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:#FAF6F8; width:100%;">
                <tr>
                  <td align="center" style="padding:32px 16px;">
                    <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="max-width:560px; width:100%; background-color:#FFFFFF; border:1px solid #EFE9EC; border-radius:16px; overflow:hidden;">
                      <tr>
                        <td style="height:5px; background-color:#C81E6D; background-image:linear-gradient(90deg, #C81E6D, #E53E8A, #FA9BBF); font-size:0; line-height:0;">&nbsp;</td>
                      </tr>
                      <tr>
                        <td style="padding:24px 32px 20px 32px; border-bottom:1px solid #F9E9EE; background-color:#FFFFFF;">
                          <table role="presentation" cellpadding="0" cellspacing="0" border="0">
                            <tr>
                              <td width="48" valign="middle" style="width:48px;">
                                <img src="cid:{{BrandLogoContentId}}" alt="Logo OCS" width="48" height="48" style="display:block; width:48px; height:48px; border-radius:999px; border:0; outline:none;" />
                              </td>
                              <td valign="middle" style="padding-left:14px;">
                                <div style="font-size:26px; font-weight:800; letter-spacing:-0.05em; line-height:1; color:#382F3E;">ocs<span style="color:#FA9BBF;">.</span></div>
                                <div style="margin-top:4px; font-size:12px; font-weight:500; color:#756A72; letter-spacing:0.01em;">Old Clothes Store · Ký gửi Thời trang</div>
                              </td>
                            </tr>
                          </table>
                        </td>
                      </tr>
                      <tr>
                        <td style="padding:28px 32px 28px 32px;">
                          <div style="margin-bottom:14px;">
                            <span style="display:inline-block; padding:5px 12px; border-radius:999px; background-color:#FBF3F6; border:1px solid #F9E9EE; color:#C81E6D; font-size:11px; font-weight:700; letter-spacing:0.08em; text-transform:uppercase;">{{encodedBadge}}</span>
                          </div>
                          <h1 style="margin:0 0 12px 0; font-size:22px; line-height:1.3; font-weight:700; color:#28252E;">{{encodedHeading}}</h1>
                          <p style="margin:0 0 10px 0; font-size:15px; line-height:1.6; color:#382F3E;">{{greetingHtml}}</p>
                          <p style="margin:0 0 24px 0; font-size:14px; line-height:1.65; color:#5E545C;">{{encodedIntro}}</p>
                          <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:#FBF3F6; border:1.5px solid #FA9BBF; border-radius:14px;">
                            <tr>
                              <td align="center" style="padding:22px 16px;">
                                <div style="font-size:11px; font-weight:700; letter-spacing:0.12em; text-transform:uppercase; color:#8D536C; margin-bottom:10px;">MÃ XÁC THỰC OTP</div>
                                <div style="font-family:'Courier New', Courier, monospace; font-size:34px; line-height:1.15; font-weight:800; letter-spacing:8px; color:#C81E6D;">{{encodedCode}}</div>
                                <div style="margin-top:12px; font-size:13px; color:#6E636B;">Mã có hiệu lực trong <strong style="color:#28252E;">{{expiryText}} phút</strong></div>
                              </td>
                            </tr>
                          </table>
                          <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="margin-top:22px; background-color:#FAF6F8; border-left:3px solid #E53E8A; border-radius:6px;">
                            <tr>
                              <td style="padding:14px 16px;">
                                <p style="margin:0 0 6px 0; font-size:13px; line-height:1.55; color:#382F3E;"><strong>Lưu ý bảo mật:</strong> {{encodedSecurity}}</p>
                                <p style="margin:0; font-size:13px; line-height:1.55; color:#6E636B;">{{encodedIgnore}}</p>
                              </td>
                            </tr>
                          </table>
                        </td>
                      </tr>
                      <tr>
                        <td align="center" style="padding:20px 32px; background-color:#FAF6F8; border-top:1px solid #EFE9EC;">
                          <div style="font-size:13px; font-weight:600; color:#382F3E;">ocs<span style="color:#E53E8A;">.</span> — Thời trang cho những hành trình tiếp theo.</div>
                          <div style="margin-top:6px; font-size:12px; line-height:1.5; color:#756A72;">Đây là email tự động từ hệ thống OCS, vui lòng không trả lời email này.</div>
                        </td>
                      </tr>
                    </table>
                  </td>
                </tr>
              </table>
            </body>
            </html>
            """;

        var plainText = $"""
            OCS — Old Clothes Store · Ký gửi Thời trang
            {heading}

            {greetingText}

            {introText}

            Mã xác thực OTP: {code}
            Mã có hiệu lực trong {expiryText} phút.

            Lưu ý bảo mật: {securityNote}
            {ignoreNote}
            """;

        return new RenderedEmailContent(html, plainText);
    }

    private static byte[] LoadBrandLogoBytes()
    {
        using var stream = typeof(EmailTemplateBuilder).Assembly.GetManifestResourceStream(BrandLogoResourceName)
            ?? throw new InvalidOperationException($"Không tìm thấy tài nguyên logo email '{BrandLogoResourceName}'.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
