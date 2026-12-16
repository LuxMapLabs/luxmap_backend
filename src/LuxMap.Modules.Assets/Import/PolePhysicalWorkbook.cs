namespace LuxMap.Modules.Assets.Import;

/// <summary>Vietnamese Excel choices normalize to the same values used by the JSON API.</summary>
internal static class PolePhysicalWorkbook
{
    public static string? Display(string column, string? value) => (column, value) switch {
        ("material", "reinforced_concrete") => "Bê tông cốt thép",
        ("material", "wood") => "Gỗ",
        ("material", "steel") => "Thép",
        ("material", "other") or ("cross_section_shape", "other") => "Khác",
        ("cross_section_shape", "round") => "Tròn",
        ("cross_section_shape", "square") => "Vuông",
        ("cross_section_shape", "polygon") => "Đa giác",
        _ => value,
    };

    public static string Normalize(string column, string value)
    {
        var text = value.Trim().Normalize(System.Text.NormalizationForm.FormC).ToLowerInvariant();
        return (column, text) switch {
            ("is_owned", "có") => "true",
            ("is_owned", "không") => "false",
            ("material", "bê tông cốt thép") => "reinforced_concrete",
            ("material", "gỗ") => "wood",
            ("material", "thép") => "steel",
            ("material", "khác") => "other",
            ("cross_section_shape", "tròn") => "round",
            ("cross_section_shape", "vuông") => "square",
            ("cross_section_shape", "đa giác") => "polygon",
            ("cross_section_shape", "khác") => "other",
            ("is_owned" or "material" or "cross_section_shape", _) => text,
            _ => value,
        };
    }
}
