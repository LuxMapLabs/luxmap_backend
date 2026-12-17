using System.Text;

namespace LuxMap.Modules.Assets.Import;

internal static class ReviewedImportHeaders
{
    private static readonly Dictionary<ImportKind, Dictionary<string, string>> Aliases = new()
    {
        [ImportKind.Segments] = Map(
            ("Mã tuyến", "external_ref"), ("Tên tuyến", "segment_name"), ("Cấp đường", "road_class"),
            ("Chiều dài (m)", "length_m"), ("Hình tuyến", "geom_wkt")),
        [ImportKind.Cabinets] = Map(
            ("Mã tủ", "external_ref"), ("Tên tủ", "cabinet_name"), ("Vị trí tủ", "geom_wkt"),
            ("Ngày lắp đặt", "install_date"), ("Đơn vị quản lý", "managing_unit"),
            ("Công suất định mức (kVA)", "rated_capacity_kva"), ("Chu kỳ bảo trì (tháng)", "maintenance_interval_months"),
            ("Hết bảo hành", "warranty_expiry")),
        [ImportKind.Feeders] = Map(
            ("Mã mạch", "external_ref"), ("Tên mạch", "feeder_name"), ("Thuộc tủ", "cabinet_external_ref"),
            ("Độ tin cậy liên kết tủ", "cabinet_source")),
        [ImportKind.Poles] = Map(
            ("Mã cột", "external_ref"), ("Thuộc tuyến", "segment_external_ref"), ("Thuộc mạch", "feeder_external_ref"),
            ("Độ tin cậy liên kết mạch", "feeder_source"), ("Vị trí cột", "geom_wkt"),
            ("Gần điểm nhạy cảm", "near_sensitive_poi"), ("Ghi chú", "note"),
            ("Ngày lắp đặt", "install_date"), ("Đơn vị quản lý", "managing_unit"), ("Trạng thái ban đầu", "initial_status"),
            ("Thuộc đơn vị quản lý", "is_owned"), ("Chất liệu trụ", "material"), ("Chất liệu khác", "material_other"), ("Chiều cao trụ (m)", "height_m"),
            ("Kích thước ngang trụ (mm)", "cross_section_size_mm"), ("Hình dạng tiết diện trụ", "cross_section_shape"), ("Hình dạng tiết diện khác", "cross_section_shape_other")),
        [ImportKind.Fixtures] = Map(
            ("Gắn trên cột", "pole_external_ref"), ("Mã đèn", "lamp_code"), ("Mã đèn thực tế", "lamp_code"),
            ("Model đèn", "lamp_model"), ("Nhà sản xuất", "manufacturer"), ("Loại đèn", "fixture_type"), ("Nguồn điện", "power_source"),
            ("Công suất (W)", "lamp_watt"), ("Ngày lắp", "install_date"), ("Ngày tháo", "removed_date"),
            ("Hết bảo hành", "warranty_expiry"), ("Ghi chú", "note"), ("Tuổi thọ danh định (giờ)", "rated_lifetime_hours")),
    };

    private static Dictionary<string, string> Map(params (string Label, string Key)[] aliases) =>
        aliases.ToDictionary(pair => pair.Label, pair => pair.Key, StringComparer.OrdinalIgnoreCase);

    public static WorkbookSheets.Layout Layout(WorkbookSheets.Layout layout)
    {
        var extra = layout.Kind switch
        {
            ImportKind.Cabinets => new[] { "install_date", "managing_unit", "rated_capacity_kva", "maintenance_interval_months" },
            ImportKind.Poles => ["install_date", "managing_unit", "is_owned", "material", "height_m", "cross_section_size_mm", "cross_section_shape", "material_other", "cross_section_shape_other"],
            ImportKind.Fixtures => ["lamp_code", "lamp_model", "rated_lifetime_hours", "manufacturer"],
            _ => [],
        };
        var required = layout.Kind == ImportKind.Fixtures
            ? layout.Required.Where(column => column != "fixture_type").Append("lamp_code").ToArray() : layout.Required;
        return layout with { Columns = [.. layout.Columns.Except(["action", "lamp_count"]), .. extra], Required = required };
    }

    public static string Normalize(WorkbookSheets.Layout layout, string header)
    {
        var trimmed = string.Join(' ', header.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Normalize(NormalizationForm.FormC);
        return Aliases[layout.Kind].TryGetValue(trimmed, out var key)
            ? key : layout.Columns.FirstOrDefault(c => c.Equals(trimmed, StringComparison.OrdinalIgnoreCase)) ?? trimmed;
    }
}
