using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using LuxMap.Modules.Identity.Accounts;

namespace LuxMap.Modules.Statistics;

internal static class ReportEmailTemplate
{
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <param name="sender">The Manager who sent it, or who set up the schedule; null when that account is gone.</param>
    public static (string Subject, string Text, string Html) Render(ReportDispatchKind kind, string? sender, string communeName,
        string? segmentName, string? note, DateTimeOffset local, DateOnly from, DateOnly to, ReportSummary summary,
        bool hasPdf, Uri dashboard)
    {
        const string title = "Báo cáo tình trạng chiếu sáng";
        var scope = segmentName ?? "Tất cả tuyến";
        var nights = string.Create(CultureInfo.InvariantCulture, $"đêm {from:dd/MM/yyyy} đến đêm {to:dd/MM/yyyy}");
        var sentAt = string.Create(CultureInfo.InvariantCulture, $"{local:HH:mm dd/MM/yyyy} (giờ Việt Nam)");
        var sentBy = kind switch
        {
            ReportDispatchKind.Weekly => "Báo cáo tự động hằng tuần",
            ReportDispatchKind.Monthly => "Báo cáo tự động hằng tháng",
            _ => $"Người gửi: {sender}",
        };

        var attention = Attention(summary);
        var headline = attention.Count == 0 ? "không có điểm cần chú ý"
            : string.Join(", ", new[]
            {
                summary.Out > 0 ? $"{summary.Out} cột mất sáng" : null,
                summary.OverdueOrders > 0 ? $"{summary.OverdueOrders} phiếu quá hạn" : null,
                summary.Out == 0 && summary.OverdueOrders == 0 ? $"{summary.Open} sự cố đang mở" : null,
            }.OfType<string>());
        var subject = string.Create(CultureInfo.InvariantCulture,
                $"[LuxMap] {(segmentName is null ? communeName : $"{communeName} - {segmentName}")}: {headline} ({local:dd/MM/yyyy})")
            .Replace('\r', ' ').Replace('\n', ' ');

        var percent = summary.Poles == 0 ? "–" : string.Create(Vietnamese, $"{100d * summary.Normal / summary.Poles:0.#}%");
        var normalLine = $"cột sáng bình thường ({summary.Normal}/{summary.Poles})"
            + (summary.Unknown > 0 ? $", {summary.Unknown} cột chưa quét" : "");
        (string Label, int Value)[] figures =
        [
            ("Sự cố phát hiện trong kỳ", summary.Detected),
            ("Sự cố đang mở", summary.Open),
            ("Phiếu quá hạn", summary.OverdueOrders),
        ];
        var footer = (hasPdf ? "Bản đầy đủ đính kèm dạng PDF. " : "")
            + "Số tình trạng và tồn đọng tính tại thời điểm gửi. Mail tự động từ LuxMap.";

        var text = new StringBuilder()
            .Append(title).Append(" - ").AppendLine(communeName)
            .AppendLine(sentBy)
            .Append("Phạm vi: ").AppendLine(scope)
            .Append("Kỳ báo cáo: ").AppendLine(nights)
            .Append("Thời điểm gửi: ").AppendLine(sentAt)
            .AppendLine()
            .Append(percent).Append(' ').AppendLine(normalLine);
        foreach (var (label, value) in figures) text.Append(label).Append(": ").Append(value).AppendLine();
        if (attention.Count > 0)
        {
            text.AppendLine().AppendLine("Cần chú ý:");
            foreach (var item in attention) text.Append("- ").AppendLine(item);
        }
        if (!string.IsNullOrWhiteSpace(note)) text.AppendLine().Append("Ghi chú của quản lý: ").AppendLine(note);
        text.AppendLine().Append("Xem chi tiết: ").AppendLine(dashboard.AbsoluteUri).AppendLine().Append(footer);

        var cells = string.Concat(figures.Select(f => $"""
            <td width="33%" style="background:#f4f7fb;border-radius:8px;padding:12px;vertical-align:top">
              <div style="font-size:22px;font-weight:600;color:#0f2a44">{f.Value}</div>
              <div style="font-size:12px;color:#5f6b7a">{Encoder.Encode(f.Label)}</div>
            </td>
            """));
        var attentionHtml = attention.Count == 0 ? "" : $"""
            <h2 style="font-size:15px;color:#0f2a44;margin:20px 0 6px">Cần chú ý</h2>
            <ul style="margin:0;padding-left:18px;font-size:14px;line-height:1.7">{string.Concat(attention.Select(a => $"<li>{Encoder.Encode(a)}</li>"))}</ul>
            """;
        var noteHtml = string.IsNullOrWhiteSpace(note) ? "" : $"""
            <div style="border-left:3px solid #0b72d9;background:#f4f9ff;padding:10px 14px;margin-top:20px;font-size:14px">
              <strong>Ghi chú của quản lý</strong><br>{Encoder.Encode(note.ReplaceLineEndings("\n")).Replace("\n", "<br>").Replace("&#xA;", "<br>")}
            </div>
            """;
        var html = $"""
            <!doctype html>
            <html lang="vi">
            <body style="margin:0;background:#eef1f5;font-family:'Segoe UI',Arial,sans-serif;color:#1f2933">
              <table role="presentation" width="100%" cellspacing="0" cellpadding="16"><tr><td align="center">
                <table role="presentation" width="100%" cellspacing="0" cellpadding="24" style="max-width:600px;background:#fff;border-top:4px solid #0b72d9;border-radius:8px;text-align:left">
                  <tr><td>
                    <table role="presentation" cellspacing="0" cellpadding="0" border="0"><tr>
                      <td valign="middle"><img {AccountMailTemplate.LogoSourceAttribute} alt="" width="32" height="32" style="display:block;border:0;border-radius:8px"></td>
                      <td valign="middle" style="padding-left:10px;font-size:16px;font-weight:700;color:#0b72d9">LuxMap</td>
                    </tr></table>
                    <h1 style="font-size:20px;color:#0f2a44;margin:8px 0 4px">{title} - {Encoder.Encode(communeName)}</h1>
                    <div style="font-size:13px;color:#5f6b7a">{Encoder.Encode(sentBy)} · {Encoder.Encode(scope)} · {Encoder.Encode(nights)}</div>
                    <div style="font-size:36px;font-weight:700;color:#0b72d9;margin-top:18px">{percent}</div>
                    <div style="font-size:14px;margin-bottom:14px">{Encoder.Encode(normalLine)}</div>
                    <table role="presentation" width="100%" cellspacing="6" cellpadding="0" style="margin:0 -6px"><tr>{cells}</tr></table>
                    {attentionHtml}
                    {noteHtml}
                    <div style="margin-top:22px"><a href="{Encoder.Encode(dashboard.AbsoluteUri)}" style="display:inline-block;background:#0b72d9;color:#fff;text-decoration:none;padding:11px 20px;border-radius:8px;font-size:14px">Xem chi tiết trên LuxMap</a></div>
                    <p style="color:#5f6b7a;font-size:12px;margin-top:22px">{Encoder.Encode(footer)} Gửi lúc {Encoder.Encode(sentAt)}.</p>
                  </td></tr>
                </table>
              </td></tr></table>
            </body>
            </html>
            """;
        return (subject, text.ToString(), html);
    }

    private static List<string> Attention(ReportSummary s)
    {
        var items = new List<string>();
        if (s.Out > 0)
        {
            var where = string.Join(", ", s.OutBySegment.Select(x => $"{x.Segment} ({x.Out})"));
            items.Add($"{s.Out} cột mất sáng" + (where.Length > 0 ? $", nhiều nhất tại {where}" : "") + ".");
        }
        if (s.Dim > 0) items.Add($"{s.Dim} cột sáng yếu.");
        if (s.OpenUnassigned > 0)
            items.Add($"{s.OpenUnassigned}/{s.Open} sự cố đang mở chưa phân lịch xử lý"
                + (s.UnassignedSevere > 0 ? $", trong đó {s.UnassignedSevere} sự cố mức cao trở lên." : "."));
        if (s.OverdueOrders > 0) items.Add($"{s.OverdueOrders} phiếu quá hạn, trễ lâu nhất {s.LongestOverdueDays} ngày.");
        if (s.Unknown > 0) items.Add($"{s.Unknown} cột chưa quét, chưa kết luận được tình trạng.");
        if (s.ExpiredWarranties > 0) items.Add($"{s.ExpiredWarranties} bóng đèn đã hết bảo hành.");
        return items;
    }
}
