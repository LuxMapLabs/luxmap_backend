using System.Text.Json.Nodes;
using LuxMap.Modules.WorkOrders;
using LuxMap.Modules.Assets.Maintenance;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LuxMap.Api.OpenApi;

/// <summary>Work-order wire rules that the OpenAPI generator cannot infer from the action and DTO types.</summary>
public sealed class WorkOrderSchemaFilter : ISchemaFilter, IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.MethodInfo.DeclaringType != typeof(WorkOrdersController)) return;
        if (context.MethodInfo.Name == nameof(WorkOrdersController.UploadEvidence) &&
            operation.RequestBody?.Content?.TryGetValue("multipart/form-data", out var multipart) == true &&
            multipart.Schema is OpenApiSchema { Properties: { } properties })
        {
            var kind = WireValues(false, "cabinet", "iot_node");
            kind.Description = "Required on maintenance orders only. Other work-order kinds reject this field.";
            properties["asset_kind"] = kind;
            if (properties["asset_id"] is OpenApiSchema id)
                id.Description = "Required on maintenance orders only. The exact ID paired with asset_kind in asset_targets.";
        }
        if (context.MethodInfo.Name == nameof(WorkOrdersController.Evidence))
            foreach (var filter in operation.Parameters?.OfType<OpenApiParameter>().Where(p => p.Name == "asset_id") ?? [])
                filter.Description = "Exact cabinet or node ID. Applies before count and pagination. No matching photos returns an empty page.";
    }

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
        if (context.Type == typeof(WorkOrderAssetItem) || context.Type == typeof(MaintenanceTargetDetails))
            concrete.Properties["asset_kind"] = WireValues(false, "cabinet", "iot_node");
        if (context.Type == typeof(EvidenceItem))
        {
            var assetKind = WireValues(true, "cabinet", "iot_node");
            assetKind.Enum!.Add(null!);
            assetKind.Description = "Assigned maintenance asset kind, or null for older order-level photos and other evidence.";
            concrete.Properties["asset_kind"] = assetKind;
        }
        if (context.Type == typeof(MaintenanceTarget))
        {
            concrete.Properties["asset_kind"] = WireValues(false, "cabinet", "iot_node");
            concrete.Required = new HashSet<string> { "asset_kind", "asset_id" };
            concrete.AdditionalPropertiesAllowed = false;
        }
        if (context.Type == typeof(CreateWorkOrderRequest))
        {
            foreach (var name in new[] { "work_order_id", "wo_status", "cluster_id", "priority_score" }) concrete.Properties.Remove(name);
            // BE-15: the anchor commune is client-chosen for a survey only; inspection/repair derive it.
            concrete.Properties["commune_id"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Description = "Survey only (required): the anchor commune. Rejected for all other kinds, whose commune comes from their faults, segment or maintenance assets.",
            };
            concrete.Properties["asset_targets"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array, MinItems = 1, MaxItems = 200,
                Items = context.SchemaGenerator.GenerateSchema(typeof(MaintenanceTarget), context.SchemaRepository),
                Description = "Maintenance only: 1..200 distinct cabinet/node targets in one commune, in request order. Poles/fixtures forbidden; cannot accompany commune_id, fault_ids, segment_id, segment_ids or pole_ids, even null. Immutable after create.",
            };
            concrete.Description = "WO-5 (provisional): repair requires fault_ids; inspection requires fault_ids OR segment_id; "
                + "survey (BE-15, provisional) requires commune_id and an ordered segment_ids; "
                + "pole_gps_update (WO-POLE-GPS PG-2, provisional) requires segment_id and 1..200 pole_ids on it; maintenance (AM-B, provisional) requires asset_targets only. Server-owned fields are rejected.";
        }
        if (context.Type == typeof(PatchWorkOrderRequest))
        {
            foreach (var name in new[] { "commune_id", "wo_status", "assigned_to", "fault_ids", "task_kind", "segment_id", "segment_ids", "pole_ids", "asset_targets" }) concrete.Properties.Remove(name);
            concrete.Properties["title"] = new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 1, MaxLength = 200 };
            foreach (var name in new[] { "due_date", "scheduled_date" }) concrete.Properties[name] = new OpenApiSchema
            {
                Type = JsonSchemaType.String | JsonSchemaType.Null, Format = "date", Description = "Absent preserves; null clears.",
            };
        }
        if (context.Type == typeof(FollowUpWorkOrderRequest)) concrete.Properties.Remove("asset_targets");
        if (context.Type == typeof(AssignWorkOrderRequest))
        {
            concrete.Properties["assigned_to"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null };
            concrete.Required ??= new HashSet<string>();
            concrete.Required.Add("assigned_to");
        }
        if (context.Type == typeof(FaultOutcomeRequest))
        {
            concrete.Properties["diagnosis"] = new OpenApiSchema {
                Type = JsonSchemaType.String,
                Enum = [System.Text.Json.Nodes.JsonValue.Create("circuit_fault")!, System.Text.Json.Nodes.JsonValue.Create("iot_measurement_fault")!],
                Description = "Only decisive electrical IoT inspection outcomes: fault_present requires circuit_fault or iot_measurement_fault. Omit both diagnosis fields for fault_absent, inconclusive or other fault channels; even explicit null is rejected."
            };
            concrete.Properties["diagnosis_note"] = new OpenApiSchema {
                Type = JsonSchemaType.String, MinLength = 1, MaxLength = 2000,
                Description = "Required nonblank description for fault_present electrical IoT diagnoses, trimmed (1..2000 chars); otherwise omit, including null."
            };
        }
        if (context.Type == typeof(CompleteWorkOrderRequest))
        {
            concrete.Properties["fault_outcomes"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                Items = context.SchemaGenerator.GenerateSchema(typeof(FaultOutcomeRequest), context.SchemaRepository),
                Description = "Required exactly once per linked fault for inspection; forbidden for maintenance, repair, survey, GPS or segment-only inspection. Electrical IoT fault_present requires circuit_fault or iot_measurement_fault and diagnosis_note (trimmed, 1..2000 chars). Omit both diagnosis fields for fault_absent/inconclusive (explicit null is rejected). IoT measurement faults are rejected at Manager verification and excluded from repair follow-up; legacy reports remain readable and actionable.",
            };
            concrete.Properties["report_note"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String, MinLength = 10,
                Description = "Trimmed report, at least 10 characters. Maintenance: at most 2000; first completion copies it into every target's immutable visit log. Return/recompletion changes only the work-order report.",
            };
            concrete.Properties["pole_locations"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                MinItems = 1,
                Items = context.SchemaGenerator.GenerateSchema(typeof(PoleLocationReport), context.SchemaRepository),
                Description = "WO-POLE-GPS PG-10: required for pole_gps_update (each a pole of the order, once); forbidden for other kinds. Kept on the order until verify. "
                    + "observed_lamp_state (PG-17) is optional, on any pole of the order (PG-23). "
                    + "A pole in gps_optional_pole_ids may omit lat, lng and accuracy_m when it sends observed_lamp_state (PG-24); it is then not moved. "
                    + "captured_at in the future is refused with 400. captured_at before the day the order was created (Asia/Ho_Chi_Minh) is accepted and flagged: captured_before_order = true on the response items (PG-25).",
            };
        }
    }
    private static OpenApiSchema WireValues(bool nullable, params string[] values) => new()
    {
        Type = nullable ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String,
        Enum = [.. values.Select(value => (JsonNode)JsonValue.Create(value)!)],
    };

}
