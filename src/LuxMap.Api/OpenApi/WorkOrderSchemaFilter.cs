using System.Text.Json.Nodes;
using LuxMap.Modules.WorkOrders;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LuxMap.Api.OpenApi;

/// <summary>Wire types for BE-23's presence-aware fields; runtime retains missing versus null.</summary>
public sealed class WorkOrderSchemaFilter : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema is not OpenApiSchema concrete || concrete.Properties is null) return;
        if (context.Type == typeof(PolePhotoItem))
        {
            concrete.Properties["final_cv_state"] = WireValues(true, "on", "off");
            concrete.Properties["cv_state"] = WireValues(true, "on", "off", "inconclusive");
            concrete.Properties["ai_status"] = WireValues(false, "available", "unavailable");
            concrete.Properties["decision"] = WireValues(true, "confirm", "reject");
            concrete.Properties["status_reason"] = WireValues(true, "applied", "classification_preserved", "not_newer", "rejected");
        }
        if (context.Type == typeof(PolePhotoReviewRequest))
            concrete.Properties["final_cv_state"] = WireValues(false, "on", "off");
        if (context.Type == typeof(PolePhotoDecisionRequest))
            concrete.Properties["decision"] = WireValues(false, "confirm", "reject");
        if (context.Type == typeof(CreateWorkOrderRequest))
        {
            foreach (var name in new[] { "work_order_id", "wo_status", "cluster_id", "priority_score" }) concrete.Properties.Remove(name);
            // BE-15: the anchor commune is client-chosen for a survey only; inspection/repair derive it.
            concrete.Properties["commune_id"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Description = "Survey only (required): the anchor commune. Rejected for inspection and repair, whose commune comes from the faults or segment.",
            };
            concrete.Description = "WO-5 (provisional): repair requires fault_ids; inspection requires fault_ids OR segment_id; "
                + "survey (BE-15, provisional) requires commune_id and an ordered segment_ids; "
                + "pole_gps_update (WO-POLE-GPS PG-2, provisional) requires segment_id and 1..200 pole_ids on it. Server-owned fields are rejected.";
        }
        if (context.Type == typeof(PatchWorkOrderRequest))
        {
            foreach (var name in new[] { "commune_id", "wo_status", "assigned_to", "fault_ids", "task_kind", "segment_id", "segment_ids", "pole_ids" }) concrete.Properties.Remove(name);
            concrete.Properties["title"] = new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 1, MaxLength = 200 };
            foreach (var name in new[] { "due_date", "scheduled_date" }) concrete.Properties[name] = new OpenApiSchema
            {
                Type = JsonSchemaType.String | JsonSchemaType.Null, Format = "date", Description = "Absent preserves; null clears.",
            };
        }
        if (context.Type == typeof(AssignWorkOrderRequest))
        {
            concrete.Properties["assigned_to"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null };
            concrete.Required ??= new HashSet<string>();
            concrete.Required.Add("assigned_to");
        }
        if (context.Type == typeof(CompleteWorkOrderRequest))
        {
            concrete.Properties["fault_outcomes"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                Items = context.SchemaGenerator.GenerateSchema(typeof(FaultOutcomeRequest), context.SchemaRepository),
                Description = "Required exactly once per linked fault for inspection; forbidden for repair or segment-only inspection.",
            };
            concrete.Properties["report_note"] = new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 10 };
            concrete.Properties["pole_locations"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                MinItems = 1,
                Items = context.SchemaGenerator.GenerateSchema(typeof(PoleLocationReport), context.SchemaRepository),
                Description = "WO-POLE-GPS PG-10: required for pole_gps_update (each a pole of the order, once); forbidden for other kinds. Kept on the order until verify. "
                    + "observed_lamp_state (PG-17) is optional, on any pole of the order (PG-23). "
                    + "A pole in gps_optional_pole_ids may omit lat, lng and accuracy_m when it sends observed_lamp_state (PG-24); it is then not moved.",
            };
        }
    }
    private static OpenApiSchema WireValues(bool nullable, params string[] values) => new()
    {
        Type = nullable ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String,
        Enum = [.. values.Select(value => (JsonNode)JsonValue.Create(value)!)],
    };

}
