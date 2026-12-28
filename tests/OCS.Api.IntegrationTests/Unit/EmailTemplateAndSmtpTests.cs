using System.Net.Mime;
using System.Text.RegularExpressions;
using OCS.Api.Configuration;
using OCS.Api.Interfaces.Services;
using OCS.Api.Services;

namespace OCS.Api.IntegrationTests;

public sealed class EmailTemplateAndSmtpTests
{
    private static readonly Regex SixDigitOtpRegex = new(@"\b[0-9]{6}\b", RegexOptions.Compiled);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RenderedOtpEmailsIncludeBrandLogoAndSingleSixDigitMatch(bool isPasswordReset)
    {
        const string code = "141755";
        const int expiryMinutes = 5;
        const string recipientName = "Nguyễn <Admin> & Minh";

        var rendered = isPasswordReset
            ? EmailTemplateBuilder.BuildPasswordResetEmail(code, expiryMinutes, recipientName)
            : EmailTemplateBuilder.BuildActivationEmail(code, expiryMinutes, recipientName);

        Assert.Contains("cid:ocs-logo", rendered.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("Old Clothes Store", rendered.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("5 phút", rendered.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("Nguyễn &lt;Admin&gt; &amp; Minh", rendered.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("<Admin>", rendered.HtmlBody, StringComparison.Ordinal);

        var matches = SixDigitOtpRegex.Matches(rendered.HtmlBody);
        var singleMatch = Assert.Single(matches);
        Assert.Equal(code, singleMatch.Value);

        Assert.Contains(code, rendered.PlainTextBody, StringComparison.Ordinal);
        Assert.Contains("Old Clothes Store", rendered.PlainTextBody, StringComparison.Ordinal);
        Assert.Contains(recipientName, rendered.PlainTextBody, StringComparison.Ordinal);
    }

    [Fact]
    public void EmbeddedBrandLogoIsValidPng()
    {
        var bytes = EmailTemplateBuilder.GetBrandLogoBytes();

        Assert.True(bytes.Length > 100);
        Assert.Equal((byte)0x89, bytes[0]);
        Assert.Equal((byte)0x50, bytes[1]);
        Assert.Equal((byte)0x4E, bytes[2]);
        Assert.Equal((byte)0x47, bytes[3]);
    }

    [Fact]
    public void SmtpCreateMailMessageAttachesInlineLogoLinkedResource()
    {
        var options = new EmailOptions
        {
            FromAddress = "noreply@ocs.vn",
            FromName = "OCS"
        };
        var rendered = EmailTemplateBuilder.BuildPasswordResetEmail("482910", 5, "Lan Anh");
        var message = new EmailMessage(
            "customer@example.com",
            "[OCS] Mã đặt lại mật khẩu",
            rendered.HtmlBody,
            IsHtml: true,
            PlainTextBody: rendered.PlainTextBody);

        using var mailMessage = SmtpEmailSender.CreateMailMessage(options, message);

        Assert.Equal("noreply@ocs.vn", mailMessage.From?.Address);
        Assert.Equal("OCS", mailMessage.From?.DisplayName);
        Assert.Equal(2, mailMessage.AlternateViews.Count);

        var plainView = mailMessage.AlternateViews[0];
        var htmlView = mailMessage.AlternateViews[1];
        Assert.Equal(MediaTypeNames.Text.Plain, plainView.ContentType.MediaType);
        Assert.Equal(MediaTypeNames.Text.Html, htmlView.ContentType.MediaType);

        var logoResource = Assert.Single(htmlView.LinkedResources);
        Assert.Equal(EmailTemplateBuilder.BrandLogoContentId, logoResource.ContentId);
        Assert.Equal(MediaTypeNames.Image.Png, logoResource.ContentType.MediaType);
        Assert.True(logoResource.ContentStream.Length > 0);
    }
}
