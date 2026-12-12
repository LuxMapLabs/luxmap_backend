using System.Text.Encodings.Web;
using System.Text.Unicode;
using LuxMap.Modules.Identity.Entities;

namespace LuxMap.Modules.Identity.Accounts;

/// <summary>
/// Shared layout for account and hardware-fault mail, with a plain-text alternative.
/// </summary>
/// <remarks>
/// Tables, inline styles, pixel line heights and <c>mso-padding-alt</c> support email clients such
/// as Outlook. The LuxMap name stays visible when the linked icon is blocked. Dynamic text is
/// HTML-encoded, including account values and hardware-fault details.
/// </remarks>
public static class AccountMailTemplate
{
    internal const string LogoSourceAttribute = "src=\"cid:luxmap-icon\"";

    private const string Navy = "#0f2a44";
    private const string Amber = "#f5a623";
    private const string AmberText = "#9c6000";
    private const string Ink = "#1f2933";
    private const string Muted = "#5f6b7a";
    private const string Line = "#e3e8ef";
    private const string Page = "#eef1f5";
    private const string Font = "'Segoe UI',Roboto,Helvetica,Arial,sans-serif";

    /// <summary>Encodes markup characters but keeps Vietnamese letters as they are, not as <c>&amp;#x...;</c>.</summary>
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    public static (string Subject, string Text, string Html) Render(
        AccountTokenPurpose purpose, string fullName, string username, Uri link, string expires)
    {
        var invite = purpose == AccountTokenPurpose.Invite;
        var subject = invite ? "LuxMap — Lời mời tạo tài khoản" : "LuxMap — Đặt lại mật khẩu";
        var eyebrow = invite ? "Lời mời tham gia" : "Bảo mật tài khoản";
        var heading = invite ? "Chào mừng bạn đến với LuxMap" : "Đặt lại mật khẩu";
        var opening = invite
            ? "Quản trị hệ thống LuxMap đã tạo tài khoản cho bạn. Hãy đặt mật khẩu để bắt đầu sử dụng."
            : "Hệ thống nhận được yêu cầu đặt lại mật khẩu cho tài khoản của bạn.";
        var action = invite ? "Đặt mật khẩu" : "Đặt mật khẩu mới";
        // Invited: no password yet, so sign-in is impossible until the link is used. Reset: the request
        // changes nothing until the link is used, so the current password still works.
        var ignoreNote = invite
            ? "Nếu bạn không nhận ra lời mời này, hãy bỏ qua email. Tài khoản chưa dùng được cho tới khi mật khẩu được đặt."
            : "Nếu bạn không yêu cầu đặt lại mật khẩu, hãy bỏ qua email. Mật khẩu hiện tại của bạn vẫn giữ nguyên.";
        var preheader = invite
            ? $"Tài khoản {username} đã sẵn sàng — đặt mật khẩu trước {expires}."
            : $"Liên kết đặt lại mật khẩu cho {username}, hết hạn lúc {expires}.";

        var text = $"""
            Chào {fullName},

            {opening}

            Tên đăng nhập: {username}

            {action} tại liên kết sau (hết hạn lúc {expires}, giờ Việt Nam, chỉ dùng được một lần):
            {link}

            {ignoreNote}

            LuxMap
            """;

        var afterButton = $"Liên kết có hiệu lực đến {expires} (giờ Việt Nam) và chỉ dùng được một lần.";
        return (subject, text, RenderHtml(subject, preheader, eyebrow, heading, fullName, opening,
            username, link, action, afterButton, ignoreNote));
    }

    public static (string Subject, string Text, string Html) RenderEmailChanged(
        string fullName, string username, string email, Uri link, bool hasPassword)
    {
        const string subject = "LuxMap — Đổi email thành công";
        const string opening = "Email tài khoản của bạn đã được cập nhật thành công.";
        var passwordNote = hasPassword
            ? "Mật khẩu hiện tại vẫn giữ nguyên. Bạn có thể đăng nhập bằng tên đăng nhập hoặc email mới và mật khẩu cũ."
            : "Tài khoản chưa đặt mật khẩu. Vui lòng liên hệ Quản trị để nhận lại lời mời tại email mới và đặt mật khẩu.";
        const string help = "Nếu bạn không nhận ra thay đổi này, vui lòng liên hệ Quản trị hệ thống LuxMap.";
        var text = $"""
            Chào {fullName},

            {opening}
            Tên đăng nhập: {username}
            Email mới: {email}

            {passwordNote}
            Truy cập LuxMap: {link}

            {help}
            LuxMap
            """;
        return (subject, text, RenderHtml(subject, "Email tài khoản LuxMap đã được cập nhật thành công.",
            "Thông tin tài khoản", "Đổi email thành công", fullName, opening, username, link,
            "Truy cập LuxMap", passwordNote, help, email));
    }

    public static (string Subject, string Text, string Html) RenderHardwareFault(
        string fullName, string faultId, string details, Uri link)
    {
        var subject = $"[LuxMap] Manager báo lỗi phần cứng IoT – {faultId}";
        const string opening = "Quản lý đã chuyển một sự cố phần cứng IoT để bạn kiểm tra.";
        const string signIn = "Đăng nhập LuxMap để mở trang quản lý IoT.";
        var text = $"Chào {fullName},\n\n{opening}\n\n{details}\n\nMở quản lý IoT: {link}\n\n{signIn}";
        return (subject, text, RenderHtml(subject, opening, "Sự cố IoT", "Báo lỗi phần cứng", fullName,
            opening, faultId, link, "Mở quản lý IoT", signIn, "Thông báo tự động từ LuxMap.", faultDetails: details));
    }

    private static string RenderHtml(string subject, string preheader, string eyebrow, string heading,
        string fullName, string opening, string username, Uri link, string action,
        string afterButton, string ignoreNote, string? email = null, string? faultDetails = null)
    {
        var e = Encoder;
        var emailRow = email is null ? "" : $"""
            <tr><td style="padding:12px 16px;border-top:1px solid {Line};">
              <p style="margin:0;font-size:13px;line-height:20px;color:{Muted};">Email mới</p>
              <p style="margin:2px 0 0;font-size:15px;line-height:22px;font-weight:600;color:{Navy};overflow-wrap:anywhere;word-break:break-word;">{e.Encode(email)}</p>
            </td></tr>
            """;
        var detailsRow = faultDetails is null ? "" : $"""
            <tr><td style="padding:12px 16px;border-top:1px solid {Line};font-size:14px;line-height:21px;color:{Ink};overflow-wrap:anywhere;word-break:break-word;">
            {string.Join("<br>", faultDetails.Split('\n').Select(e.Encode))}
            </td></tr>
            """;
        var html = $"""
            <!DOCTYPE html>
            <html lang="vi">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="color-scheme" content="light only">
            <title>{e.Encode(subject)}</title>
            </head>
            <body style="margin:0;padding:0;background-color:{Page};">
            <div style="display:none;mso-hide:all;max-height:0;overflow:hidden;opacity:0;color:{Page};">{e.Encode(preheader)}</div>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:{Page};">
              <tr><td align="center" style="padding:28px 12px;">
                <!--[if mso]><table role="presentation" width="560" cellpadding="0" cellspacing="0" border="0"><tr><td><![endif]-->
                <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="max-width:560px;font-family:{Font};">
                  <tr><td>
                    <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:#ffffff;border:1px solid {Line};border-top:4px solid {Amber};border-radius:14px;table-layout:fixed;">
                      <tr><td style="padding:18px 24px;border-bottom:1px solid {Line};">
                        <table role="presentation" cellpadding="0" cellspacing="0" border="0">
                          <tr>
                            <td width="44" valign="middle"><img {LogoSourceAttribute} alt="" width="44" height="44" style="display:block;border:0;border-radius:8px;"></td>
                            <td valign="middle" style="padding-left:10px;">
                              <p style="margin:0;font-size:22px;line-height:26px;font-weight:700;color:{Navy};">LuxMap</p>
                              <p style="margin:2px 0 0;font-size:12px;line-height:18px;color:{Muted};">Quản lý chiếu sáng đường giao thông nông thôn</p>
                            </td>
                          </tr>
                        </table>
                      </td></tr>
                      <tr><td style="padding:24px;color:{Ink};font-size:15px;line-height:24px;">
                        <p style="margin:0 0 8px;font-size:12px;line-height:18px;font-weight:700;color:{AmberText};">{e.Encode(eyebrow)}</p>
                        <h1 style="margin:0 0 16px;font-size:26px;line-height:32px;color:{Navy};">{e.Encode(heading)}</h1>
                        <p style="margin:0 0 8px;overflow-wrap:anywhere;word-break:break-word;">Chào <strong>{e.Encode(fullName)}</strong>,</p>
                        <p style="margin:0 0 20px;">{e.Encode(opening)}</p>
                        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:#f6f8fb;border:1px solid {Line};border-radius:8px;table-layout:fixed;">
                          <tr><td style="padding:12px 16px;">
                            <p style="margin:0;font-size:13px;line-height:20px;color:{Muted};">{(faultDetails is null ? "Tên đăng nhập" : "Mã sự cố")}</p>
                            <p style="margin:2px 0 0;font-size:15px;line-height:22px;font-weight:700;color:{Navy};overflow-wrap:anywhere;word-break:break-word;">{e.Encode(username)}</p>
                          </td></tr>
                          {emailRow}
                          {detailsRow}
                        </table>
                        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0">
                          <tr><td style="padding-top:20px;">
                            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0">
                              <tr><td align="center" bgcolor="{Navy}" style="border-radius:8px;mso-padding-alt:13px 20px;">
                                <a href="{e.Encode(link.AbsoluteUri)}" target="_blank" style="display:block;padding:13px 20px;font-size:15px;line-height:20px;font-weight:700;color:#ffffff;text-decoration:none;border-radius:8px;">{e.Encode(action)}</a>
                              </td></tr>
                            </table>
                          </td></tr>
                        </table>
                        <p style="margin:12px 0 0;font-size:13px;line-height:20px;color:{Muted};">{e.Encode(afterButton)}</p>
                      </td></tr>
                      <tr><td style="border-top:1px solid {Line};padding:16px 24px;font-size:13px;line-height:20px;color:{Muted};">{e.Encode(ignoreNote)}</td></tr>
                    </table>
                  </td></tr>
                  <tr><td align="center" style="padding:16px 8px 0;font-size:12px;line-height:18px;color:{Muted};">Email tự động từ LuxMap. Vui lòng không trả lời.</td></tr>
                </table>
                <!--[if mso]></td></tr></table><![endif]-->
              </td></tr>
            </table>
            </body>
            </html>
            """;

        return html;
    }
}
