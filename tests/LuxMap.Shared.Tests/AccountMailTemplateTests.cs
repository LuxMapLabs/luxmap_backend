using System.Text.RegularExpressions;
using LuxMap.Modules.Identity.Accounts;
using LuxMap.Modules.Identity.Entities;
using MimeKit;

namespace LuxMap.Shared.Tests;

/// <summary>Account mail rendering and MIME structure.</summary>
public class AccountMailTemplateTests
{
    private static readonly EmailOptions MailOptions = new()
    {
        Host = "localhost",
        Port = 1025,
        FromAddress = "no-reply@luxmap.local",
        FromName = "LuxMap",
        WebAppBaseUrl = new Uri("http://localhost:5173"),
    };

    [Fact]
    public void Email_change_template_uses_the_same_layout_and_encodes_account_values()
    {
        var (subject, text, html) = AccountMailTemplate.RenderEmailChanged("Nguyễn <script>An</script>",
            "an\"><b>", "new+<x>@example.invalid", new Uri("https://luxmap.com.vn/"), true);
        Assert.Equal("LuxMap — Đổi email thành công", subject);
        Assert.Contains("mật khẩu cũ", text);
        Assert.Contains("mật khẩu cũ", html);
        Assert.Contains("&lt;x&gt;@example.invalid", html);
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("\"><b>", html);
        Assert.Contains("#0f2a44", html);
        Assert.Contains("#f5a623", html);
        Assert.Contains("href=\"https://luxmap.com.vn/\"", html);
        Assert.DoesNotContain("set-password?token=", html);
    }

    [Fact]
    public void Email_change_for_an_invited_account_does_not_claim_a_password_already_exists()
    {
        var (_, text, html) = AccountMailTemplate.RenderEmailChanged("An", "an", "an@example.invalid", new Uri("https://luxmap.com.vn/"), false);
        Assert.Contains("Tài khoản chưa đặt mật khẩu", text);
        Assert.Contains("nhận lại lời mời", html);
        Assert.DoesNotContain("mật khẩu cũ", text);
    }

    private static readonly Uri Link = new("http://localhost:5173/set-password?token=abc-DEF_123&x=1");

    [Fact]
    public void A_display_name_or_username_with_markup_is_shown_as_text_never_as_html()
    {
        var (_, text, html) = AccountMailTemplate.Render(
            AccountTokenPurpose.Invite, "An <script>alert(1)</script>", "a\"><b>x", Link, "14:09 ngày 08/10/2026");

        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("\"><b>", html);
        Assert.Contains("An &lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("An <script>alert(1)</script>", text);
    }

    [Fact]
    public void Vietnamese_letters_stay_readable_in_the_html()
    {
        var (_, _, html) = AccountMailTemplate.Render(AccountTokenPurpose.Invite, "Nguyễn Văn An", "an", Link, "14:09 ngày 08/10/2026");

        Assert.Contains("Nguyễn Văn An", html);
        Assert.Contains("Đặt mật khẩu", html);
    }

    [Fact]
    public void Both_versions_carry_the_same_link_and_the_html_button_points_at_it()
    {
        var (_, text, html) = AccountMailTemplate.Render(AccountTokenPurpose.Reset, "An", "an", Link, "14:09 ngày 08/10/2026");

        Assert.Contains(Link.AbsoluteUri, text);
        Assert.Contains("href=\"http://localhost:5173/set-password?token=abc-DEF_123&amp;x=1\"", html);
    }

    /// <summary>The button is the only place the link appears in the HTML; the raw URL lives in the plain-text part.</summary>
    [Fact]
    public void The_html_links_only_through_the_button_without_printing_the_raw_url()
    {
        var (_, _, html) = AccountMailTemplate.Render(AccountTokenPurpose.Invite, "An", "an", Link, "14:09 ngày 08/10/2026");

        Assert.Single(Regex.Matches(html, "set-password\\?token="));
    }

    [Theory]
    [InlineData(AccountTokenPurpose.Invite, "Tài khoản chưa dùng được cho tới khi mật khẩu được đặt.")]
    [InlineData(AccountTokenPurpose.Reset, "Mật khẩu hiện tại của bạn vẫn giữ nguyên.")]
    public void The_ignore_note_says_what_happens_if_the_mail_is_ignored(AccountTokenPurpose purpose, string note)
    {
        var (_, text, html) = AccountMailTemplate.Render(purpose, "An", "an", Link, "14:09 ngày 08/10/2026");

        Assert.Contains(note, text);
        Assert.Contains(note, html);
        Assert.DoesNotContain("Nếu bạn không yêu cầu việc này", html);
    }

    [Theory]
    [InlineData(AccountTokenPurpose.Invite, "LuxMap — Lời mời tạo tài khoản", ">Đặt mật khẩu<")]
    [InlineData(AccountTokenPurpose.Reset, "LuxMap — Đặt lại mật khẩu", ">Đặt mật khẩu mới<")]
    public void Each_purpose_has_its_own_subject_and_button(AccountTokenPurpose purpose, string subject, string button)
    {
        var rendered = AccountMailTemplate.Render(purpose, "An", "an", Link, "14:09 ngày 08/10/2026");

        Assert.Equal(subject, rendered.Subject);
        Assert.Contains(button, rendered.Html);
    }

    /// <summary>Clients show the LAST alternative they can render: plain text must come first, HTML last.</summary>
    [Fact]
    public void The_mime_message_is_multipart_alternative_with_text_before_html()
    {
        var mime = SmtpEmailSender.ToMime(new EmailMessage("an@example.invalid", "An", "Chủ đề", "văn bản", "<p>html</p>"), MailOptions);

        var alternative = Assert.IsType<MultipartAlternative>(mime.Body);
        Assert.Equal(["text/plain", "text/html"], alternative.Select(part => part.ContentType.MimeType));
        Assert.Equal("LuxMap", mime.From.Mailboxes.Single().Name);
    }

    [Fact]
    public void Email_change_mail_carries_its_logo_inline_and_preserves_the_plain_text_alternative()
    {
        var (subject, text, html) = AccountMailTemplate.RenderEmailChanged(
            "Nguyễn Văn An", "an", "an@example.invalid", MailOptions.WebAppBaseUrl, true);
        var mime = SmtpEmailSender.ToMime(new EmailMessage("an@example.invalid", "An", subject, text, html), MailOptions);
        using var wire = new MemoryStream();
        mime.WriteTo(wire);
        wire.Position = 0;
        var received = MimeMessage.Load(wire);

        var alternative = Assert.IsType<MultipartAlternative>(received.Body);
        Assert.Equal(["text/plain", "multipart/related"], alternative.Select(part => part.ContentType.MimeType));
        Assert.Equal(text.ReplaceLineEndings(), received.TextBody!.ReplaceLineEndings());
        var related = Assert.IsType<MultipartRelated>(alternative[1]);
        var htmlPart = Assert.IsType<TextPart>(related.Root);
        var image = Assert.IsType<MimePart>(related[1]);
        Assert.Equal("image/png", image.ContentType.MimeType);
        Assert.Contains($"<img src=\"cid:{image.ContentId}\" alt=\"\"", htmlPart.Text);
        Assert.Contains("href=\"http://localhost:5173/\"", htmlPart.Text);
        Assert.Contains(">LuxMap</p>", htmlPart.Text);
        Assert.Empty(received.Attachments);

        using var logo = new MemoryStream();
        Assert.NotNull(image.Content);
        image.Content.DecodeTo(logo);
        Assert.Equal<byte>([137, 80, 78, 71, 13, 10, 26, 10], logo.ToArray().Take(8));
    }
}
