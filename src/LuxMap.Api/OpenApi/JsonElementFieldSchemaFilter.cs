using System.Text.Json;
using System.Text.Json.Nodes;
using LuxMap.Modules.Assets.Crud;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LuxMap.Api.OpenApi;

/// <summary>
/// Gives the <see cref="JsonElement"/> request fields a real type in the spec: <c>SetPoleFeederRequest.feeder_id</c>,
/// and the pole note of <c>SetPoleNoteRequest</c> and <c>UpdatePoleRequest</c> (POLE-NOTE).
/// </summary>
/// <remarks>
/// The property is a <see cref="JsonElement"/> at runtime so an ABSENT key and an explicit
/// <c>null</c> stay distinguishable — see <see cref="SetPoleFeederRequest"/>. Swashbuckle has nothing
/// to infer from that and emits <c>"feeder_id": {}</c>, an untyped field. FM-04 generates the Kotlin
/// DTOs from this file, so WP6 would get <c>Any</c> where <c>String?</c> belongs.
/// <para>
/// A <see cref="ISchemaFilter"/> rather than <c>options.MapType&lt;JsonElement&gt;()</c>: MapType is
/// global, and <c>JsonElement</c> genuinely means "arbitrary JSON" anywhere else it might be used. The
/// narrow fix stays narrow.
/// </para>
/// <para>
/// ⚠️ Schema only. The binding is untouched — a missing key is still a 400, and that behaviour is what
/// keeps an empty body from silently clearing a pole's circuit.
/// </para>
/// </remarks>
public sealed class JsonElementFieldSchemaFilter : ISchemaFilter
{
    /// <summary>(request type, JSON property) → what the field means. Each is a nullable string on the wire.</summary>
    private static readonly Dictionary<(Type Type, string Property), string> Fields = new()
    {
        [(typeof(UpdateCabinetRequest), "warranty_expiry")] = "Optional YYYY-MM-DD; absent keeps, null clears.",
        [(typeof(LuxMap.Modules.IOT.Registry.UpdateIotNodeRequest), "warranty_expiry")] = "Optional YYYY-MM-DD; absent keeps, null clears.",
        [(typeof(SetPoleFeederRequest), "feeder_id")] =
            "The feeder this pole hangs off, or null when it is on no circuit at all. "
            + "The key is REQUIRED: omitting it is a 400, so an empty body cannot silently clear it.",
        [(typeof(SetPoleNoteRequest), "note")] =
            "The engineer's note on this pole, at most 1000 characters; null or blank clears it. "
            + "The key is REQUIRED: omitting it is a 400, so an empty body cannot silently clear it.",
        [(typeof(UpdatePoleRequest), "segment_id")] =
            "The pole's road segment, or null for a pole that is on no segment yet (POLE-SEGMENT-NULL). "
            + "The key is REQUIRED: omitting it is a 400, so a form written before this change cannot silently unassign a pole.",
        [(typeof(UpdatePoleRequest), "note")] =
            "The engineer's note. OPTIONAL and the one field this full replacement keeps when absent: "
            + "leave the key out to keep the note, send null or blank to clear it, text (at most 1000 characters) to overwrite it.",
        [(typeof(UpdateFeederRequest), "cabinet_id")] =
            "The cabinet this circuit leaves from (CAB-6). OPTIONAL and KEPT when absent: leave the key out to keep the cabinet, "
            + "send null to detach the feeder, an id to move it. A feeder a device switches cannot move or be detached (409).",
        [(typeof(CreatePoleRequest), "feeder_source")] = FeederSource,
        [(typeof(UpdatePoleRequest), "feeder_source")] = FeederSource,
        [(typeof(SetPoleFeederRequest), "feeder_source")] = FeederSource,
        [(typeof(CreateFeederRequest), "cabinet_source")] = CabinetSource,
        [(typeof(UpdateFeederRequest), "cabinet_source")] = CabinetSource,
        [(typeof(LuxMap.Modules.IOT.Registry.SetRelayRequest), "feeder_id")] =
            "The feeder this relay switches — it must leave from the device's own cabinet (CAB-4) — or null to unwire the relay. "
            + "The key is REQUIRED: omitting it is a 400, so an empty body cannot silently unwire a relay.",
    };

    /// <summary>Keys that must be PRESENT (null is a legal value): listed in <c>required</c>, as they were while the field was a plain [Required] string.</summary>
    private static readonly HashSet<(Type Type, string Property)> RequiredKeys = [(typeof(UpdatePoleRequest), "segment_id")];

    private const string FeederSource =
        "Provenance of the pole → feeder relation (TOPO-INFER): verified | inferred. OPTIONAL: absent = inferred for a new or moved "
            + "feeder, KEPT when the feeder stays. null while a feeder is set, or a label with no feeder, is 400.";

    private const string CabinetSource =
        "Provenance of the feeder → cabinet relation (TOPO-INFER D-10): verified | inferred. OPTIONAL: absent = inferred for a new or "
            + "moved cabinet, KEPT when the cabinet stays. null while a cabinet is set, or a label with no cabinet, is 400.";

    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        if (schema is not OpenApiSchema concrete || concrete.Properties is null)
        {
            return;
        }

        // ASSET-MAINTENANCE C: typed nullable register keys with presence-aware PUT semantics.
        var cabinetRegister = context.Type == typeof(CreateCabinetRequest) || context.Type == typeof(UpdateCabinetRequest);
        var poleRegister = context.Type == typeof(CreatePoleRequest) || context.Type == typeof(UpdatePoleRequest);
        var nodeRegister = context.Type == typeof(LuxMap.Modules.IOT.Registry.CreateIotNodeRequest)
            || context.Type == typeof(LuxMap.Modules.IOT.Registry.UpdateIotNodeRequest);
        if (cabinetRegister || poleRegister || nodeRegister)
        {
            foreach (var (name, type, format) in new[]
            {
                ("install_date", JsonSchemaType.String, "date"), ("managing_unit", JsonSchemaType.String, (string?)null),
                ("is_owned", JsonSchemaType.Boolean, (string?)null), ("material", JsonSchemaType.String, (string?)null),
                ("height_m", JsonSchemaType.Number, "double"), ("cross_section_size_mm", JsonSchemaType.Number, "double"),
                ("cross_section_shape", JsonSchemaType.String, (string?)null),
                ("material_other", JsonSchemaType.String, (string?)null), ("cross_section_shape_other", JsonSchemaType.String, (string?)null),
                ("rated_capacity_kva", JsonSchemaType.Number, "double"), ("maintenance_interval_months", JsonSchemaType.Integer, "int32"),
            })
            {
                if (!concrete.Properties.TryGetValue(name, out var property) || property is not OpenApiSchema field) continue;
                field.Type = type | JsonSchemaType.Null;
                field.Format = format;
                field.Description = "Nullable asset register field. POST omission/null = unknown; PUT omission preserves, explicit null clears.";
                if (name == "is_owned") { field.Type = JsonSchemaType.Boolean; field.Description = "POST omission defaults to false; PUT omission preserves. Null is invalid."; }
                if (name is "height_m" or "cross_section_size_mm") field.ExclusiveMinimum = "0";
                if (name == "material") { field.Enum = [.. PolePhysicalInput.Materials.Select(v => (JsonNode)JsonValue.Create(v)!), null!]; field.Description += " Values: reinforced_concrete, wood, steel, other."; }
                if (name == "cross_section_shape") { field.Enum = [.. PolePhysicalInput.Shapes.Select(v => (JsonNode)JsonValue.Create(v)!), null!]; field.Description += " Values: round, square, polygon, other. Size at base of body excluding foundation: diameter / side / across flats in mm. When other and size is set, cross_section_shape_other must describe the shape and how it was measured. Validated on the final POST/PUT state, including preserved fields."; }
                if (name is "material_other" or "cross_section_shape_other") { field.MaxLength = 128; field.Description += " Optional custom label, trimmed, only when the corresponding material/shape is other. Changing to a standard choice clears it automatically. For cross_section_shape_other, this field must contain the shape and measurement method when other has a size; note is only a location/field note."; }
                if (name == "cross_section_shape_other") field.Description += " Null/blank is rejected with 400 VALIDATION_FAILED (details.field=cross_section_shape_other) when cross_section_shape=other and cross_section_size_mm is set. Omitted PUT preserves the current description.";
                if (name == "managing_unit") { field.MaxLength = 256; field.Description += " Trimmed; blank clears."; }
                if (name == "maintenance_interval_months") { field.Minimum = "1"; field.Maximum = "120"; }
                if (name == "rated_capacity_kva") { field.ExclusiveMinimum = "0"; field.Description += " Finite and strictly positive."; }
            }
        }

        // POLE-SEGMENT-NULL: a plain nullable string on create, so the spec has to say what absent / null / blank mean.
        if (context.Type == typeof(CreatePoleRequest) && concrete.Properties.TryGetValue("segment_id", out var created) && created is OpenApiSchema segment)
        {
            segment.Description = "The pole's road segment. OPTIONAL: absent or null creates a pole that is on no segment yet; "
                + "a blank string is a 400; an id that does not exist (or is out of scope) is a 404.";
        }

        if ((context.Type == typeof(CreateSegmentRequest) || context.Type == typeof(UpdateSegmentRequest))
            && concrete.Properties.TryGetValue("pole_ids", out var membership) && membership is OpenApiSchema poleIds)
        {
            poleIds.Type = JsonSchemaType.Array;
            poleIds.MaxItems = 2000;
            poleIds.UniqueItems = true;
            poleIds.Items = new OpenApiSchema { Type = JsonSchemaType.String, Pattern = "^POLE-[0-9]{4,}$" };
            poleIds.Description = "Optional unordered set; order is never stored. Absent keeps membership on PUT "
                + "(empty on POST); [] detaches visible poles on PUT; null is 400. ASSET-SEG-1 SELF-SIGNED.";
        }

        foreach (var ((type, name), description) in Fields)
        {
            if (type == context.Type && concrete.Properties.TryGetValue(name, out var property) && property is OpenApiSchema field)
            {
                field.Type = JsonSchemaType.String | JsonSchemaType.Null;
                field.Description = description;
                if (name == "warranty_expiry") field.Format = "date";
                if (RequiredKeys.Contains((type, name)))
                {
                    (concrete.Required ??= new HashSet<string>()).Add(name);
                    field.MaxLength = 32;
                }
            }
        }
        if ((poleRegister || context.Type == typeof(SetPoleNoteRequest)) &&
            concrete.Properties.TryGetValue("note", out var noteProperty) && noteProperty is OpenApiSchema noteSchema)
        {
            noteSchema.Description += " Location/field notes only. Independent of the cross-section measurement description in cross_section_shape_other.";
        }
    }
}
