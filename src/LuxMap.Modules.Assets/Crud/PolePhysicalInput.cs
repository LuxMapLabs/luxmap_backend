using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Shared.Http;

namespace LuxMap.Modules.Assets.Crud;

/// <summary>Presence-aware pole properties, validated before the tracked entity is changed.</summary>
public static class PolePhysicalInput
{
    public static readonly IReadOnlyList<string> Materials = ["reinforced_concrete", "wood", "steel", "other"];
    public static readonly IReadOnlyList<string> Shapes = ["round", "square", "polygon", "other"];

    public static void Apply(Pole pole, JsonElement owned, JsonElement material, JsonElement height,
        JsonElement size, JsonElement shape, string? effectiveNote,
        JsonElement materialOther = default, JsonElement shapeOther = default)
    {
        var nextOwned = owned.ValueKind switch {
            JsonValueKind.Undefined => pole.IsOwned,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw OptionalJson.Invalid("is_owned"),
        };
        var nextMaterial = Choice(material, pole.Material, "material", Materials);
        var nextHeight = Positive(height, pole.HeightM, "height_m");
        var nextSize = Positive(size, pole.CrossSectionSizeMm, "cross_section_size_mm");
        var nextShape = Choice(shape, pole.CrossSectionShape, "cross_section_shape", Shapes);
        var nextMaterialOther = OtherText(materialOther, pole.MaterialOther, nextMaterial, "material_other");
        var nextShapeOther = OtherText(shapeOther, pole.CrossSectionShapeOther, nextShape, "cross_section_shape_other");
        ValidateMeasurementNote(nextShape, nextSize, effectiveNote);
        pole.IsOwned = nextOwned;
        pole.Material = nextMaterial;
        pole.MaterialOther = nextMaterialOther;
        pole.HeightM = nextHeight;
        pole.CrossSectionSizeMm = nextSize;
        pole.CrossSectionShape = nextShape;
        pole.CrossSectionShapeOther = nextShapeOther;
    }

    public static bool MissingMeasurementNote(string? shape, bool hasSize, string? note)
        => shape == "other" && hasSize && string.IsNullOrWhiteSpace(note);

    public static void ValidateMeasurementNote(string? shape, double? size, string? note)
    {
        if (MissingMeasurementNote(shape, size.HasValue, note))
            throw PoleNoteInput.Invalid("note must describe the measurement method when cross_section_shape is other and cross_section_size_mm is set.");
    }

    public static string? OtherText(JsonElement value, string? current, string? choice, string field)
    {
        var sent = value.ValueKind != JsonValueKind.Undefined;
        var text = sent ? OptionalJson.Text(value, field)?.Trim() : current;
        if (text?.Length > 128) throw OptionalJson.Invalid(field);
        if (string.IsNullOrWhiteSpace(text)) text = null;
        if (choice == "other") return text;
        if (sent && text is not null) throw OptionalJson.Invalid(field);
        return null;
    }

    private static string? Choice(JsonElement value, string? current, string field, IReadOnlyList<string> choices)
    {
        if (value.ValueKind == JsonValueKind.Undefined) return current;
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.String && choices.Contains(value.GetString())) return value.GetString();
        throw OptionalJson.Invalid(field);
    }

    private static double? Positive(JsonElement value, double? current, string field)
    {
        if (value.ValueKind == JsonValueKind.Undefined) return current;
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var n) && double.IsFinite(n) && n > 0) return n;
        throw OptionalJson.Invalid(field);
    }
}
