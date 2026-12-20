using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace LuxMap.Modules.Statistics;

internal static class ReportEmailTemplate
{
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    public static (string Subject, string Text, string Html) Render(string fullName, string communeName,
        string? segmentName, string? note, DateTimeOffset local, (DateOnly From, DateOnly To)? period)
    {
        const string title = "Báo cáo tình trạng chiếu sáng";
        const string footer = "Báo cáo đính kèm dạng PDF. Mail gửi tự động từ hệ thống LuxMap, vui lòng không trả lời.";
        var subjectScope = segmentName is null ? communeName : $"{communeName} - {segmentName}";
        subjectScope = subjectScope.Replace('\r', ' ').Replace('\n', ' ');
        var subject = FormattableString.Invariant($"[LuxMap] {title} - {subjectScope} - {local:dd/MM/yyyy}");
        var scope = segmentName ?? "Tất cả tuyến";
        var sentAt = FormattableString.Invariant($"{local:HH:mm dd/MM/yyyy} (giờ Việt Nam)");
        var nights = period is { } p ? FormattableString.Invariant($"đêm {p.From:dd/MM/yyyy} đến đêm {p.To:dd/MM/yyyy}") : null;
        var text = $"""
            Người gửi: {fullName} (Quản lý xã {communeName})
            Phạm vi: {scope}
            Thời điểm gửi: {sentAt}
            """;
        if (nights is not null) text += $"\nKỳ báo cáo: {nights}";
        if (!string.IsNullOrWhiteSpace(note)) text += $"\n\nLời nhắn: {note}";
        text += $"\n\n{footer}";

        var noteHtml = string.IsNullOrWhiteSpace(note) ? "" : $"""
            <p><strong>Lời nhắn:</strong> {Encoder.Encode(note.ReplaceLineEndings("\n")).Replace("\n", "<br>")}</p>
            """;
        var periodHtml = nights is null ? "" : $"<p><strong>Kỳ báo cáo:</strong> {Encoder.Encode(nights)}</p>";
        var html = $"""
            <!doctype html>
            <html lang="vi">
            <body style="margin:0;background:#eef1f5;font-family:'Segoe UI',Arial,sans-serif;color:#1f2933">
              <table role="presentation" width="100%" cellspacing="0" cellpadding="24"><tr><td align="center">
                <table role="presentation" width="100%" cellspacing="0" cellpadding="24" style="max-width:600px;background:#fff;border-top:4px solid #f5a623;text-align:left">
                  <tr><td>
                    <strong style="color:#0f2a44">LuxMap</strong>
                    <h1 style="font-size:24px;color:#0f2a44">{title}</h1>
                    <p><strong>Người gửi:</strong> {Encoder.Encode(fullName)} (Quản lý xã {Encoder.Encode(communeName)})</p>
                    <p><strong>Phạm vi:</strong> {Encoder.Encode(scope)}</p>
                    <p><strong>Thời điểm gửi:</strong> {Encoder.Encode(sentAt)}</p>
                    {periodHtml}
                    {noteHtml}
                    <p style="color:#5f6b7a">{footer}</p>
                  </td></tr>
                </table>
              </td></tr></table>
            </body>
            </html>
            """;
        return (subject, text, html);
    }
}
