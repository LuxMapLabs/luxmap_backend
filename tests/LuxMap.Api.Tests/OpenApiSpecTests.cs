using System.Text.Json;
using LuxMap.Persistence.Conventions;
using LuxMap.Shared.Authorization;

namespace LuxMap.Api.Tests;

/// <summary>
/// Three things WP6 depends on directly (FM-04 generates Kotlin DTOs). Get any of them wrong and
/// Retrofit/kotlinx generates the wrong types, breaking the whole Android module.
/// </summary>
public class OpenApiSpecTests(LuxMapSwaggerFactory factory) : IClassFixture<LuxMapSwaggerFactory>
{
    private static JsonElement? cachedSpec;
    private static readonly Lock SpecLock = new();

    private JsonElement Spec
    {
        get
        {
            lock (SpecLock)
            {
                cachedSpec ??= JsonDocument.Parse(
                    factory.CreateClient().GetStringAsync("/swagger/v1/swagger.json").GetAwaiter().GetResult())
                    .RootElement.Clone();

                return cachedSpec.Value;
            }
        }
    }

    [Fact]
    public void Electrical_inspection_diagnosis_is_optional_but_not_nullable_and_describes_new_rule()
    {
        var properties = Schema("FaultOutcomeRequest").GetProperty("properties");
        var diagnosis = properties.GetProperty("diagnosis");
        Assert.Equal(new[] { "circuit_fault", "iot_measurement_fault" }, diagnosis.GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        Assert.False(diagnosis.TryGetProperty("nullable", out var nullable) && nullable.GetBoolean());
        Assert.Contains("fault_present requires circuit_fault or iot_measurement_fault", diagnosis.GetProperty("description").GetString());
        var note = properties.GetProperty("diagnosis_note");
        Assert.Equal(1, note.GetProperty("minLength").GetInt32());
        Assert.Equal(2000, note.GetProperty("maxLength").GetInt32());
        Assert.False(note.TryGetProperty("nullable", out nullable) && nullable.GetBoolean());
        Assert.False(properties.TryGetProperty("diagnosis_provided", out _));
        Assert.False(properties.TryGetProperty("diagnosis_note_provided", out _));
    }

    [Fact]
    public void Pole_free_text_has_nullable_string_schemas_no_enums_and_no_other_fields()
    {
        foreach (var name in new[] { "CreatePoleRequest", "UpdatePoleRequest" })
        foreach (var field in new[] { "material", "cross_section_shape" })
        {
            var property = Schema(name).GetProperty("properties").GetProperty(field);
            Assert.Equal("string", property.GetProperty("type").GetString());
            Assert.True(property.GetProperty("nullable").GetBoolean());
            Assert.Equal(128, property.GetProperty("maxLength").GetInt32());
            Assert.False(property.TryGetProperty("enum", out _));
        }
        foreach (var name in new[] { "PoleListItem", "PoleMapDetail" })
        foreach (var field in new[] { "material", "cross_section_shape" })
            Assert.True(Schema(name).GetProperty("properties").TryGetProperty(field, out _));
    }

    [Fact]
    public void Pole_physical_validation_rules_are_published_for_json_and_workbook_clients()
    {
        foreach (var name in new[] { "CreatePoleRequest", "UpdatePoleRequest" })
            Assert.Contains("Free text", Schema(name).GetProperty("properties").GetProperty("cross_section_shape").GetProperty("description").GetString());
        foreach (var name in new[] { "CreatePoleRequest", "UpdatePoleRequest", "PoleListItem", "PoleMapDetail" })
        foreach (var field in new[] { "material_other", "cross_section_shape_other" })
            Assert.False(Schema(name).GetProperty("properties").TryGetProperty(field, out _));
        Assert.Contains("Location/field notes only", Schema("SetPoleNoteRequest").GetProperty("properties").GetProperty("note").GetProperty("description").GetString());
        var paths = Spec.GetProperty("paths");
        var preview = paths.GetProperty("/api/v1/assets/import/workbook/preview").GetProperty("post").GetProperty("description").GetString();
        Assert.Contains("Number cells", preview);
        Assert.Contains("8.50 equals stored 8.5", preview);
        Assert.Contains("note", preview);
        Assert.Contains("IMPORT_PREVIEW_STALE", paths.GetProperty("/api/v1/assets/import/workbook/commit").GetProperty("post").GetProperty("description").GetString());
    }

    [Fact]
    public void Iot_episode_history_links_a_nullable_fault_without_changing_episode_statuses()
    {
        var properties = Schema("IotDiagnosticHistoryItem").GetProperty("properties");
        Assert.True(properties.GetProperty("fault_id").GetProperty("nullable").GetBoolean());
        var status = properties.GetProperty("fault_status");
        Assert.Equal("string", status.GetProperty("type").GetString());
        Assert.True(status.GetProperty("nullable").GetBoolean());
        var values = status.GetProperty("enum").EnumerateArray().ToArray();
        Assert.Contains(values, v => v.ValueKind == JsonValueKind.Null);
        Assert.Equal(new[] { "confirmed", "detected", "in_progress", "rejected", "resolved", "verified" },
            values.Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()).Order().ToArray());
    }

    [Fact]
    public void Citizen_nullable_object_and_enum_references_are_marked_nullable_with_a_type()
    {
        // CCA-8: a bare $ref hides that the value can be null, so FE / mobile generate a never-null type.
        var aiHint = Schema("CitizenPhotoItem").GetProperty("properties").GetProperty("ai_hint");
        Assert.True(aiHint.GetProperty("nullable").GetBoolean());
        Assert.Equal("object", aiHint.GetProperty("type").GetString());
        Assert.EndsWith("/CitizenPhotoAiHint", Assert.Single(aiHint.GetProperty("allOf").EnumerateArray()).GetProperty("$ref").GetString());
        // Still listed as required: the key is always present, its value may be null.
        Assert.Contains(Schema("CitizenPhotoItem").GetProperty("required").EnumerateArray(), v => v.GetString() == "ai_hint");
        var severity = Schema("AcceptCitizenReportRequest").GetProperty("properties").GetProperty("severity");
        Assert.True(severity.GetProperty("nullable").GetBoolean());
        Assert.Equal("string", severity.GetProperty("type").GetString());
        // Non-nullable references stay bare.
        var pending = Schema("CitizenScreeningSource").GetProperty("properties").GetProperty("pending");
        Assert.False(pending.TryGetProperty("nullable", out _));
        Assert.True(pending.TryGetProperty("$ref", out _));
    }

    private JsonElement Schema(string name)
        => Spec.GetProperty("components").GetProperty("schemas").GetProperty(name);

    [Fact]
    public void Asset_maintenance_publishes_typed_registers_history_due_and_the_signed_work_order_kind()
    {
        foreach (var name in new[] { "CreateCabinetRequest", "UpdateCabinetRequest", "CreatePoleRequest", "UpdatePoleRequest", "CreateIotNodeRequest", "UpdateIotNodeRequest" })
        {
            var schema = Schema(name);
            var date = schema.GetProperty("properties").GetProperty("install_date");
            Assert.Equal("string", date.GetProperty("type").GetString());
            Assert.Equal("date", date.GetProperty("format").GetString());
            Assert.True(date.GetProperty("nullable").GetBoolean());
            if (schema.TryGetProperty("required", out var required)) Assert.DoesNotContain(required.EnumerateArray(), v => v.GetString() == "install_date");
            Assert.Contains("PUT omission preserves", date.GetProperty("description").GetString());
        }
        Assert.Equal("number", Schema("UpdateCabinetRequest").GetProperty("properties").GetProperty("rated_capacity_kva").GetProperty("type").GetString());
        Assert.Equal("integer", Schema("UpdateIotNodeRequest").GetProperty("properties").GetProperty("maintenance_interval_months").GetProperty("type").GetString());
        foreach (var name in new[] { "RegisterNodeRequest", "UpdateNodeRequest" })
        {
            Assert.False(Schema(name).GetProperty("properties").TryGetProperty("install_date", out _));
            Assert.False(Schema(name).GetProperty("properties").TryGetProperty("maintenance_interval_months", out _));
        }
        Assert.Equal("^AMT-[0-9]{6,}$", Schema("AssetMaintenanceItem").GetProperty("properties").GetProperty("maintenance_id").GetProperty("pattern").GetString());
        Assert.True(Schema("MaintenanceDueItem").GetProperty("properties").GetProperty("location").GetProperty("nullable").GetBoolean());
        var request = Schema("CreateAssetMaintenanceRequest");
        Assert.False(request.GetProperty("additionalProperties").GetBoolean());
        foreach (var field in new[] { "commune_id", "data_source", "work_order_id", "created_at", "maintenance_id" }) Assert.False(request.GetProperty("properties").TryGetProperty(field, out _));
        var paths = Spec.GetProperty("paths");
        var post = paths.GetProperty("/api/v1/assets/maintenance").GetProperty("post");
        Assert.Equal("cap:manage_assets", post.GetProperty("x-luxmap-capability").GetString());
        Assert.Equal(new[] { "manager" }, post.GetProperty("x-luxmap-roles").EnumerateArray().Select(v => v.GetString()));
        Assert.True(post.GetProperty("responses").TryGetProperty("200", out _));
        Assert.True(post.GetProperty("responses").TryGetProperty("201", out _));
        Assert.Equal("cap:read_network", paths.GetProperty("/api/v1/assets/maintenance/{maintenanceId}").GetProperty("get").GetProperty("x-luxmap-capability").GetString());
        var due = paths.GetProperty("/api/v1/assets/maintenance-due").GetProperty("get");
        Assert.Equal("cap:manage_assets", due.GetProperty("x-luxmap-capability").GetString());
        Assert.Contains(due.GetProperty("parameters").EnumerateArray(), p => p.GetProperty("name").GetString() == "page_size");
        Assert.Equal(new[] { "inspection", "repair", "survey", "pole_gps_update", "maintenance" }, Schema("TaskKind").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
    }

    [Fact]
    public void Maintenance_targets_and_bundle_are_explicit_and_the_target_capability_is_unchanged()
    {
        var target = Schema("MaintenanceTarget");
        Assert.Equal(new[] { "cabinet", "iot_node" }, target.GetProperty("properties").GetProperty("asset_kind").GetProperty("enum").EnumerateArray().Select(x => x.GetString()));
        Assert.False(target.GetProperty("additionalProperties").GetBoolean());
        var body = Schema("CreateWorkOrderRequest").GetProperty("properties").GetProperty("asset_targets");
        Assert.Equal(1, body.GetProperty("minItems").GetInt32()); Assert.Equal(200, body.GetProperty("maxItems").GetInt32());
        Assert.False(Schema("PatchWorkOrderRequest").GetProperty("properties").TryGetProperty("asset_targets", out _));
        Assert.True(Schema("WorkOrderItem").GetProperty("properties").TryGetProperty("asset_targets", out _));
        Assert.True(Schema("WorkOrderDetail").GetProperty("properties").TryGetProperty("maintenance_ids", out _));
        Assert.True(Schema("SyncBundle").GetProperty("properties").TryGetProperty("maintenance_assets", out _));
        Assert.Equal("cap:read_work_orders", Spec.GetProperty("paths").GetProperty("/api/v1/work-orders/{id}/assets").GetProperty("get").GetProperty("x-luxmap-capability").GetString());
    }

    [Fact]
    public void Pole_history_kind_and_last_maintenance_source_are_additive_but_poles_have_no_due_interval()
    {
        Assert.Equal(new[] { "cabinet", "iot_node", "pole" }, Schema("MaintenanceAssetKind").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        foreach (var name in new[] { "PoleListItem", "PoleMapDetail" })
        {
            var properties = Schema(name).GetProperty("properties");
            var source = properties.GetProperty("last_maintenance_source");
            Assert.True(source.GetProperty("nullable").GetBoolean());
            Assert.Equal(new[] { "repair", "maintenance", null }, source.GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
            Assert.False(properties.TryGetProperty("maintenance_interval_months", out _));
            Assert.False(properties.TryGetProperty("next_maintenance_due", out _));
        }
        foreach (var name in new[] { "CreatePoleRequest", "UpdatePoleRequest" })
            Assert.False(Schema(name).GetProperty("properties").TryGetProperty("maintenance_interval_months", out _));
        var paths = Spec.GetProperty("paths");
        foreach (var (route, expected) in new[]
        {
            ("/api/v1/assets/maintenance", new[] { "cabinet", "iot_node", "pole" }),
            ("/api/v1/assets/maintenance-due", new[] { "cabinet", "iot_node" }),
        })
        {
            var kind = Assert.Single(paths.GetProperty(route).GetProperty("get").GetProperty("parameters").EnumerateArray(), p => p.GetProperty("name").GetString() == "asset_kind");
            Assert.Equal(expected, kind.GetProperty("schema").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        }
        Assert.Equal(new[] { "cabinet", "iot_node" }, Schema("MaintenanceDueItem").GetProperty("properties")
            .GetProperty("asset_kind").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
    }

    [Fact]
    public void Iot_node_export_is_an_authorized_excel_download_with_commune_filter()
    {
        var operation = Spec.GetProperty("paths").GetProperty("/api/v1/iot/nodes/export").GetProperty("get");
        var file = operation.GetProperty("responses").GetProperty("200").GetProperty("content")
            .GetProperty("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet").GetProperty("schema");
        Assert.Equal("binary", file.GetProperty("format").GetString());
        Assert.Contains(operation.GetProperty("parameters").EnumerateArray(), p => p.GetProperty("name").GetString() == "commune_id");
        Assert.Equal("cap:read_network", operation.GetProperty("x-luxmap-capability").GetString());
    }

    [Fact]
    public void Fixture_runtime_exposes_hours_on_details_but_only_rated_lifetime_is_writable()
    {
        foreach (var name in new[] { "ActiveFixture", "PoleMapFixture" })
        {
            var fields = Schema(name).GetProperty("properties");
            foreach (var field in new[] { "rated_lifetime_hours", "total_on_hours", "remaining_lifetime_hours",
                         "runtime_tracked_from", "runtime_updated_at" })
                Assert.True(fields.GetProperty(field).GetProperty("nullable").GetBoolean());
            Assert.True(fields.GetProperty("remaining_lifetime_hours").GetProperty("readOnly").GetBoolean());
        }
        foreach (var name in new[] { "CreateFixtureRequest", "UpdateFixtureRequest" })
        {
            var fields = Schema(name).GetProperty("properties");
            Assert.True(fields.TryGetProperty("rated_lifetime_hours", out _));
            Assert.False(fields.TryGetProperty("total_on_hours", out _));
            Assert.False(fields.TryGetProperty("rated_lifetime_hours_specified", out _));
        }
    }

    [Fact]
    public void Lux_readings_and_pole_photos_carry_the_LUX_PHOTO_link()
    {
        foreach (var name in new[] { "CreateLuxReadingRequest", "LuxReadingResponse", "LuxReadingWithLuminanceResponse" })
            Assert.True(Schema(name).GetProperty("properties").TryGetProperty("photo_id", out _), name);
        var photo = Schema("PolePhotoItem").GetProperty("properties");
        foreach (var field in new[] { "lux_id", "lux_value", "lux_measured_at" })
            Assert.True(photo.TryGetProperty(field, out _), field);
    }

    [Fact]
    public void Lux_readings_pole_photos_and_pole_detail_carry_the_LUX_BASELINE_verdict()
    {
        Assert.True(Schema("CreateLuxReadingRequest").GetProperty("properties").TryGetProperty("protocol", out _));
        foreach (var field in new[] { "samples", "sensor_height_m", "module_id", "module_firmware_version_id", "optical_filter_transmittance" })
            Assert.True(Schema("LuxProtocolRequest").GetProperty("properties").TryGetProperty(field, out _), field);
        foreach (var name in new[] { "LuxReadingResponse", "LuxReadingWithLuminanceResponse" })
            foreach (var field in new[] { "protocol", "evaluation" })
                Assert.True(Schema(name).GetProperty("properties").TryGetProperty(field, out _), $"{name}.{field}");
        foreach (var field in new[] { "classified_as", "baseline_ratio", "baseline_value", "baseline_member_count", "dim_threshold_ratio",
                     "dim_evaluation_eligible", "expected_ratio", "reason_codes", "evaluated_at" })
            Assert.True(Schema("LuxEvaluationResponse").GetProperty("properties").TryGetProperty(field, out _), field);
        foreach (var field in new[] { "lux_classified_as", "lux_baseline_ratio", "lux_reason_codes" })
            Assert.True(Schema("PolePhotoItem").GetProperty("properties").TryGetProperty(field, out _), field);
        foreach (var field in new[] { "stationary_luminance_baseline", "stationary_luminance_history" })
            Assert.True(Schema("PoleMapDetail").GetProperty("properties").TryGetProperty(field, out _), field);
    }

    [Fact]
    public void Scheduling_suggestions_publish_manager_policy_wire_kinds_and_real_pagination()
    {
        foreach (var path in new[] { "/api/v1/work-orders/suggestions", "/api/v1/work-orders/suggestions/items" })
        {
            var get = Spec.GetProperty("paths").GetProperty(path).GetProperty("get");
            Assert.Equal("cap:manage_work_orders", get.GetProperty("x-luxmap-capability").GetString());
            Assert.Equal(new[] { "manager" }, get.GetProperty("x-luxmap-roles").EnumerateArray().Select(x => x.GetString()!));
        }
        var parameters = Spec.GetProperty("paths").GetProperty("/api/v1/work-orders/suggestions/items").GetProperty("get")
            .GetProperty("parameters").EnumerateArray().ToDictionary(x => x.GetProperty("name").GetString()!);
        Assert.True(parameters["kind"].GetProperty("required").GetBoolean());
        Assert.Equal(new[] { "fault_inspection", "fault_repair", "missing_gps", "survey_needed", "overdue" },
            parameters["kind"].GetProperty("schema").GetProperty("enum").EnumerateArray().Select(x => x.GetString()!));
        Assert.Equal(50, parameters["page_size"].GetProperty("schema").GetProperty("default").GetInt32());
        Assert.Equal(200, parameters["page_size"].GetProperty("schema").GetProperty("maximum").GetInt32());
        Assert.Equal("field", parameters["data_source"].GetProperty("schema").GetProperty("default").GetString());
    }

    [Fact]
    public void Iot_gateway_identity_is_derived_from_server_id_in_new_contract()
    {
        Assert.False(Schema("RegisterNodeRequest").GetProperty("properties").TryGetProperty("gateway_id", out _));
        Assert.False(Schema("RegisteredNode").GetProperty("properties").TryGetProperty("gateway_id", out _));
        Assert.True(Schema("IotGatewayCredential").GetProperty("properties").TryGetProperty("server_id", out _));
        Assert.True(Schema("IotServerStatus").GetProperty("properties").TryGetProperty("credential_issued", out _));
        foreach (var method in new[] { "get", "post", "delete" })
            Assert.True(Spec.GetProperty("paths").GetProperty("/api/v1/iot/servers/{serverId}/credential").TryGetProperty(method, out _));
    }

    [Fact]
    public void Iot_node_excel_import_has_a_required_file_admin_policy_and_row_results()
    {
        var op = Spec.GetProperty("paths").GetProperty("/api/v1/iot/nodes/import").GetProperty("post");
        Assert.Equal(LuxMapPolicies.ManageSettings, op.GetProperty("x-luxmap-capability").GetString());
        Assert.Equal(new[] { "system_admin" }, op.GetProperty("x-luxmap-roles").EnumerateArray().Select(v => v.GetString()));
        var body = op.GetProperty("requestBody").GetProperty("content").GetProperty("multipart/form-data").GetProperty("schema");
        Assert.Contains("file", body.GetProperty("required").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal("binary", body.GetProperty("properties").GetProperty("file").GetProperty("format").GetString());
        var result = Schema("IotNodeImportResult").GetProperty("properties");
        foreach (var field in new[] { "sheet", "total", "created", "existing", "failed", "items" })
            Assert.True(result.TryGetProperty(field, out _));
    }

    [Fact]
    public void Iot_node_registration_exposes_the_source_fields_and_warranty()
    {
        var fields = Schema("RegisterNodeRequest").GetProperty("properties").EnumerateObject()
            .Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "device_id", "feeder_id", "nominal_current_ma",
            "nominal_power_mw", "nominal_voltage", "radius_km", "server_id", "warranty_expiry" }, fields);
    }

    [Fact]
    public void Iot_node_update_has_seven_fields_and_feeder_unlink_has_no_body()
    {
        Assert.True(Schema("IotNodeStatus").GetProperty("properties").TryGetProperty("feeder_id", out _));
        Assert.True(Schema("IotNodeSourceDetails").GetProperty("properties").TryGetProperty("cabinet_id", out _));
        var fields = Schema("UpdateNodeRequest").GetProperty("properties").EnumerateObject()
            .Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "device_id", "feeder_id", "nominal_current_ma", "nominal_power_mw",
            "nominal_voltage", "radius_km", "server_id" }, fields);
        var unlink = Spec.GetProperty("paths").GetProperty("/api/v1/iot/nodes/{nodeId}/feeder").GetProperty("delete");
        Assert.False(unlink.TryGetProperty("requestBody", out _));
        Assert.Equal(LuxMapPolicies.ManageSettings, unlink.GetProperty("x-luxmap-capability").GetString());
        Assert.Equal(new[] { "system_admin" }, unlink.GetProperty("x-luxmap-roles").EnumerateArray().Select(v => v.GetString()));
        var delete = Spec.GetProperty("paths").GetProperty("/api/v1/iot/nodes/{nodeId}").GetProperty("delete");
        Assert.Equal(LuxMapPolicies.ManageSettings, delete.GetProperty("x-luxmap-capability").GetString());
        Assert.Equal(new[] { "system_admin" }, delete.GetProperty("x-luxmap-roles").EnumerateArray().Select(v => v.GetString()));
    }

    [Fact]
    public void Iot_server_registration_does_not_expose_internal_bridge_url()
    {
        var properties = Schema("RegisterServerRequest").GetProperty("properties");
        Assert.False(properties.TryGetProperty("base_url", out _));
        foreach (var field in new[] { "server_id", "commune_id", "location" })
            Assert.True(properties.TryGetProperty(field, out _));
    }

    [Fact]
    public void Iot_contact_and_electrical_statuses_have_separate_schemas_and_timestamps()
    {
        foreach (var name in new[] { "IotNodeStatus", "IotElectricalResult", "IotDiagnosticResult", "IotDiagnosticSummaryItem" })
        {
            var fields = Schema(name).GetProperty("properties");
            foreach (var field in new[] { "electrical_status", "last_seen_at", "last_command_ack_at" })
                Assert.True(fields.TryGetProperty(field, out _));
            Assert.Contains("fresh", fields.GetProperty("electrical_status").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
            Assert.Contains("stale", fields.GetProperty("electrical_status").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
            var contact = name is "IotNodeStatus" or "IotElectricalResult" ? "status" : "connection_status";
            Assert.Contains("online", fields.GetProperty(contact).GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
            Assert.Contains("offline", fields.GetProperty(contact).GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        }
        foreach (var (schema, field) in new[] { ("IotDiagnosticResult", "status"), ("IotDiagnosticSummaryItem", "diagnostic_status") })
            Assert.Contains("insufficient_samples", Schema(schema).GetProperty("properties")
                .GetProperty(field).GetProperty("enum").EnumerateArray().Select(value => value.GetString()));
    }

    [Fact]
    public void Feeder_history_uses_one_raw_route_with_measured_time_default_and_reception_metadata()
    {
        var paths = Spec.GetProperty("paths");
        const string root = "/api/v1/iot/feeders/{feederId}/electrical/history";
        Assert.False(paths.TryGetProperty(root + "/received", out _));
        Assert.False(paths.TryGetProperty("/api/v1/iot/nodes/{nodeId}/electrical/history", out _));
        var get = paths.GetProperty(root).GetProperty("get");
        var parameters = get.GetProperty("parameters").EnumerateArray().ToArray();
        var names = parameters.Select(parameter => parameter.GetProperty("name").GetString()).ToArray();
        foreach (var name in new[] { "from", "to", "page", "page_size", "sort_by" }) Assert.Contains(name, names);
        Assert.DoesNotContain("after", names);
        Assert.DoesNotContain("limit", names);
        var pageSize = Assert.Single(parameters, parameter => parameter.GetProperty("name").GetString() == "page_size").GetProperty("schema");
        Assert.Equal(20, pageSize.GetProperty("default").GetInt32());
        Assert.Equal(200, pageSize.GetProperty("maximum").GetInt32());
        var sort = Assert.Single(parameters, parameter => parameter.GetProperty("name").GetString() == "sort_by").GetProperty("schema");
        Assert.Equal("measured_at", sort.GetProperty("default").GetString());
        Assert.Equal(new[] { "measured_at", "received_at" }, sort.GetProperty("enum").EnumerateArray().Select(value => value.GetString()));
        Assert.True(get.TryGetProperty("x-luxmap-contract", out _));
        Assert.Equal(LuxMapPolicies.ReadNetwork, get.GetProperty("x-luxmap-capability").GetString());
        foreach (var code in new[] { "200", "400", "404", "503" })
            Assert.True(get.GetProperty("responses").TryGetProperty(code, out _));

        var result = Schema("IotFeederHistoryResult").GetProperty("properties");
        Assert.Equal(new[] { "feeder_id", "items", "page", "page_size", "repair_periods", "sort_by", "total" },
            result.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
        Assert.Equal("#/components/schemas/IotFeederHistorySample",
            result.GetProperty("items").GetProperty("items").GetProperty("$ref").GetString());
        Assert.Equal("#/components/schemas/IotFeederRepairPeriod",
            result.GetProperty("repair_periods").GetProperty("items").GetProperty("$ref").GetString());
        var fields = Schema("IotFeederHistorySample").GetProperty("properties");
        foreach (var name in new[] { "node_id", "measured_at", "received_at", "reception_type", "voltage", "current_ma", "power_mw", "lamp_command" })
            Assert.True(fields.TryGetProperty(name, out _));
        Assert.Equal(new string?[] { "live", "backfill", null },
            fields.GetProperty("reception_type").GetProperty("enum").EnumerateArray().Select(value => value.GetString()));
        foreach (var name in new[] { "measured_at", "received_at" })
            Assert.Equal("date-time", fields.GetProperty(name).GetProperty("format").GetString());
        foreach (var name in new[] { "period_start", "period_end", "sample_count", "voltage_avg", "current_ma_avg", "power_mw_avg", "is_complete" })
            Assert.False(fields.TryGetProperty(name, out _));
    }

    [Fact]
    public void Evidence_has_an_optional_nullable_pole_and_a_query_filter_but_fault_upload_does_not()
    {
        var path = Spec.GetProperty("paths").GetProperty("/api/v1/work-orders/{id}/evidence");
        var form = path.GetProperty("post").GetProperty("requestBody").GetProperty("content")
            .GetProperty("multipart/form-data").GetProperty("schema");
        Assert.Equal(new[] { "captured_at", "file", "kind", "lat", "lng" },
            form.GetProperty("required").EnumerateArray().Select(x => x.GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal("string", form.GetProperty("properties").GetProperty("pole_id").GetProperty("type").GetString());
        Assert.True(Schema("EvidenceItem").GetProperty("properties").GetProperty("pole_id").GetProperty("nullable").GetBoolean());
        var filter = Assert.Single(path.GetProperty("get").GetProperty("parameters").EnumerateArray(),
            p => p.GetProperty("name").GetString() == "pole_id");
        Assert.Equal("query", filter.GetProperty("in").GetString());
        Assert.False(filter.TryGetProperty("required", out var required) && required.GetBoolean());
        var faultForm = Spec.GetProperty("paths").GetProperty("/api/v1/faults/{id}/photos").GetProperty("post")
            .GetProperty("requestBody").GetProperty("content").GetProperty("multipart/form-data").GetProperty("schema");
        Assert.False(faultForm.GetProperty("properties").TryGetProperty("pole_id", out _));
    }

    [Fact]
    public void Maintenance_evidence_schema_publishes_the_conditional_form_nullable_result_and_asset_filter()
    {
        var path = Spec.GetProperty("paths").GetProperty("/api/v1/work-orders/{id}/evidence");
        var form = path.GetProperty("post").GetProperty("requestBody").GetProperty("content")
            .GetProperty("multipart/form-data").GetProperty("schema").GetProperty("properties");
        Assert.Equal(new[] { "cabinet", "iot_node" }, form.GetProperty("asset_kind").GetProperty("enum")
            .EnumerateArray().Select(value => value.GetString()));
        Assert.Equal("string", form.GetProperty("asset_id").GetProperty("type").GetString());

        var fields = Schema("EvidenceItem").GetProperty("properties");
        Assert.Equal(new string?[] { "cabinet", "iot_node", null }, fields.GetProperty("asset_kind").GetProperty("enum")
            .EnumerateArray().Select(value => value.GetString()));
        Assert.True(fields.GetProperty("asset_kind").GetProperty("nullable").GetBoolean());
        Assert.True(fields.GetProperty("asset_id").GetProperty("nullable").GetBoolean());

        var get = path.GetProperty("get");
        Assert.True(get.GetProperty("responses").TryGetProperty("200", out _));
        var filter = Assert.Single(get.GetProperty("parameters").EnumerateArray(), p => p.GetProperty("name").GetString() == "asset_id");
        Assert.Equal("query", filter.GetProperty("in").GetString());
    }

    [Fact]
    public void Asset_photo_contract_has_exactly_fourteen_operations_and_separate_parent_shapes()
    {
        var paths = Spec.GetProperty("paths");
        var operations = 0;
        foreach (var (kind, parent, schema) in new[] { ("poles", "pole_id", "PoleAssetPhotoItem"), ("cabinets", "cabinet_id", "CabinetAssetPhotoItem") })
        {
            var root = $"/api/v1/assets/{kind}/{{{parent}}}/photos";
            var upload = paths.GetProperty(root).GetProperty("post");
            foreach (var code in new[] { "200", "400", "404" })
                Assert.True(paths.GetProperty(root).GetProperty("get").GetProperty("responses").TryGetProperty(code, out _));
            var form = upload.GetProperty("requestBody").GetProperty("content").GetProperty("multipart/form-data").GetProperty("schema");
            Assert.Equal(new[] { "client_op_id", "photo" }, form.GetProperty("required").EnumerateArray().Select(x => x.GetString()!).Order());
            Assert.Equal(new[] { "manager", "field_engineer" }, upload.GetProperty("x-luxmap-roles").EnumerateArray().Select(x => x.GetString()));
            foreach (var code in new[] { "200", "201", "400", "404", "409", "413", "415", "503" })
                Assert.True(upload.GetProperty("responses").TryGetProperty(code, out _));
            var fields = Schema(schema).GetProperty("properties");
            Assert.True(fields.TryGetProperty(parent, out _));
            Assert.False(fields.TryGetProperty(kind == "poles" ? "cabinet_id" : "pole_id", out _));
            foreach (var path in paths.EnumerateObject().Where(p => p.Name.StartsWith(root, StringComparison.Ordinal)))
                operations += path.Value.EnumerateObject().Count(p => p.Name is "get" or "post" or "put" or "delete");
            var item = $"/api/v1/assets/{kind}/{{{parent}}}";
            foreach (var (path, verb) in new[] { (root + "/{photo_id}/cover", "put"), (item + "/cover", "delete") })
                Assert.Equal(new[] { "manager" }, paths.GetProperty(path).GetProperty(verb).GetProperty("x-luxmap-roles").EnumerateArray().Select(x => x.GetString()));
            operations++;
            Assert.True(fields.TryGetProperty("is_cover", out _));
        }
        Assert.Equal(14, operations);
        foreach (var schema in new[] { "PoleListItem", "CabinetListItem", "CabinetProperties" })
        {
            var properties = Schema(schema).GetProperty("properties");
            Assert.True(properties.TryGetProperty("photo_count", out _)); Assert.True(properties.TryGetProperty("cover_photo", out _));
        }
        foreach (var schema in new[] { "PoleDetail", "CabinetDetail", "PoleMapDetail" })
            Assert.True(Schema(schema).GetProperty("properties").TryGetProperty("asset_photos", out _));
        foreach (var schema in new[] { "PoleProperties", "SegmentProperties" })
        {
            var properties = Schema(schema).GetProperty("properties");
            Assert.False(properties.TryGetProperty("asset_photos", out _)); Assert.False(properties.TryGetProperty("photo_count", out _));
        }
    }

    [Fact]
    public void Manual_ai_detection_has_a_disjoint_web_union()
    {
        var operation = Spec.GetProperty("paths").GetProperty("/api/v1/ai/detect").GetProperty("post");
        Assert.Equal("web", operation.GetProperty("x-luxmap-client").GetString());
        var response = operation.GetProperty("responses").GetProperty("200").GetProperty("content")
            .GetProperty("application/json").GetProperty("schema");
        Assert.False(response.TryGetProperty("anyOf", out _));
        var refs = response.GetProperty("oneOf").EnumerateArray().Select(x => x.GetProperty("$ref").GetString()).Order().ToArray();
        Assert.Equal(new[] { "#/components/schemas/AiClassificationResponse", "#/components/schemas/AiDetectResponse" }, refs);
        foreach (var name in new[] { "AiClassificationResponse", "AiDetectResponse" })
        {
            var schema = Schema(name);
            Assert.False(schema.TryGetProperty("additionalProperties", out var additional) && additional.ValueKind == JsonValueKind.False);
            var properties = schema.GetProperty("properties");
            Assert.Equal(name == "AiDetectResponse" ? new[] { "night" } : new[] { "day", "unknown" },
                properties.GetProperty("classification").GetProperty("enum").EnumerateArray().Select(x => x.GetString()));
            Assert.Equal(0, properties.GetProperty("confidence_percent").GetProperty("minimum").GetInt32());
            Assert.Equal(100, properties.GetProperty("confidence_percent").GetProperty("maximum").GetInt32());
            Assert.Contains("daynight_model_version", schema.GetProperty("required").EnumerateArray().Select(x => x.GetString()));
        }
    }

    [Fact]
    public void Pole_segment_is_optional_on_create_a_required_nullable_key_on_update_and_the_list_has_the_filter()
    {
        string?[] Required(string schema) => [.. Schema(schema).GetProperty("required").EnumerateArray().Select(x => x.GetString())];

        Assert.DoesNotContain("segment_id", Required("CreatePoleRequest"));
        Assert.Contains("segment_id", Required("UpdatePoleRequest"));
        Assert.True(Schema("UpdatePoleRequest").GetProperty("properties").GetProperty("segment_id").GetProperty("nullable").GetBoolean());
        Assert.Equal(32, Schema("UpdatePoleRequest").GetProperty("properties").GetProperty("segment_id").GetProperty("maxLength").GetInt32());
        var created = Schema("CreatePoleRequest").GetProperty("properties").GetProperty("segment_id");
        Assert.True(created.GetProperty("nullable").GetBoolean());
        Assert.Contains("OPTIONAL", created.GetProperty("description").GetString());

        var parameters = Spec.GetProperty("paths").GetProperty("/api/v1/assets/poles").GetProperty("get").GetProperty("parameters").EnumerateArray();
        var filter = Assert.Single(parameters, p => p.GetProperty("name").GetString() == "unassigned_segment");
        Assert.Equal("query", filter.GetProperty("in").GetString());
        Assert.Equal("boolean", filter.GetProperty("schema").GetProperty("type").GetString());
    }

    [Fact]
    public void Work_order_pole_segment_and_position_allow_explicit_null()
    {
        var properties = Schema("WorkOrderPole").GetProperty("properties");
        Assert.True(properties.GetProperty("segment_id").GetProperty("nullable").GetBoolean());
        Assert.True(properties.GetProperty("position").GetProperty("nullable").GetBoolean());
        Assert.Equal("string", properties.GetProperty("segment_id").GetProperty("type").GetString());
        Assert.Equal("integer", properties.GetProperty("position").GetProperty("type").GetString());
    }

    [Fact]
    public void Pole_segment_read_properties_are_nullable_without_weakening_segment_identity()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "docs/openapi/luxmap-v1.5.json")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        using var consolidated = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory.FullName, "docs/openapi/luxmap-v1.5.json")));
        foreach (var document in new[] { Spec, consolidated.RootElement })
        {
            JsonElement Schema(string name) => document.GetProperty("components").GetProperty("schemas").GetProperty(name);
            foreach (var (name, field) in new[]
            {
                ("PoleListItem", "segment_id"), ("PoleDetail", "segment_name"), ("TopologyPole", "segment_id"),
                ("PoleProperties", "segment_id"), ("SyncPoleProperties", "segment_id"),
                ("PoleMapDetail", "segment_id"), ("PoleMapDetail", "segment_name"),
                ("WarrantyItem", "segment_id"), ("PublicQrInfo", "segment_name"), ("CitizenReportPole", "segment_id"),
            })
            {
                var property = Schema(name).GetProperty("properties").GetProperty(field);
                Assert.True(property.GetProperty("nullable").GetBoolean(), $"{name}.{field}");
                Assert.False(property.TryGetProperty("$ref", out _));
            }
            foreach (var name in new[] { "SegmentProperties", "SegmentListItem", "SegmentCoverage" })
            {
                var id = Schema(name).GetProperty("properties").GetProperty("segment_id");
                Assert.False(id.TryGetProperty("nullable", out var nullable) && nullable.GetBoolean(), name);
            }
            foreach (var name in new[] { "IotNodeProperties", "SyncBundle" })
            {
                var items = Schema(name).GetProperty("properties").GetProperty("segment_ids").GetProperty("items");
                Assert.False(items.TryGetProperty("nullable", out var nullable) && nullable.GetBoolean());
            }
            var operation = document.GetProperty("paths").GetProperty("/api/v1/map/cabinets/{cabinetId}/topology").GetProperty("get");
            Assert.True(operation.GetProperty("responses").TryGetProperty("409", out _));
            if (operation.TryGetProperty("summary", out var summary))
                Assert.Contains("POLE_SEGMENT_REQUIRED", summary.GetString());
            if (document.GetProperty("components").GetProperty("schemas").TryGetProperty("SegmentId", out var identity))
                Assert.False(identity.TryGetProperty("nullable", out var nullableIdentity) && nullableIdentity.GetBoolean());
            foreach (var name in new[] { "LightingPreview", "LightingRequestResult" })
                Assert.False(document.GetProperty("components").GetProperty("schemas").TryGetProperty(name, out _));
        }
    }

    [Fact]
    public void Feeder_state_is_additive_read_only_and_uses_string_enums()
    {
        Assert.Equal(new[] { "unknown", "on", "off" }, Schema("FeederPowerState").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal("string", Schema("FeederPowerState").GetProperty("type").GetString());
        Assert.Equal(new[] { "on", "off", "auto" }, Schema("FeederControlMode").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        var item = Schema("FeederListItem").GetProperty("properties");
        Assert.False(item.TryGetProperty("control", out _));
        Assert.True(item.GetProperty("node_id").GetProperty("nullable").GetBoolean());
        Assert.EndsWith("/FeederHealthState", item.GetProperty("power_state").GetProperty("$ref").GetString());
        Assert.EndsWith("/FeederPowerState", item.GetProperty("lamp_state").GetProperty("$ref").GetString());
        Assert.Equal(new[] { "unknown", "normal", "warning", "incident", "offline", "repairing" },
            Schema("FeederHealthState").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        var cabinet = Schema("CabinetProperties").GetProperty("properties");
        Assert.True(cabinet.TryGetProperty("feeder_ids", out _));
        Assert.True(cabinet.TryGetProperty("feeders", out _));
        Assert.True(Schema("CabinetFeederState").GetProperty("properties").GetProperty("relay_no").GetProperty("nullable").GetBoolean());
        foreach (var name in new[] { "PoleProperties", "PoleMapDetail", "PoleMapFixture", "IotCommandStatus", "IotElectricalResult" })
            Assert.EndsWith("/FeederPowerState", Schema(name).GetProperty("properties")
                .GetProperty("power_state").GetProperty("$ref").GetString());
        Assert.False(Schema("SegmentProperties").GetProperty("properties").TryGetProperty("power_state", out _));
        foreach (var name in new[] { "PoleProperties", "SegmentProperties", "BundlePoleProperties" })
            if (Spec.GetProperty("components").GetProperty("schemas").TryGetProperty(name, out var schema))
                Assert.DoesNotContain("control_mode", schema.GetRawText());

        var source = Schema("UpdateNodeRequest").GetProperty("properties");
        Assert.True(source.TryGetProperty("feeder_id", out _));
        Assert.False(source.TryGetProperty("relay_no", out _));
        Assert.False(source.TryGetProperty("pole_id", out _));
    }

    [Fact]
    public void Every_operation_publishes_its_client_surface()
    {
        var operations = Spec.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject()).ToArray();

        Assert.NotEmpty(operations);
        foreach (var operation in operations)
        {
            Assert.Contains(operation.Value.GetProperty("x-luxmap-client").GetString(),
                new[] { "mobile", "web", "shared" });
        }
    }

    [Theory]
    [InlineData("post", "/api/v1/auth/login", "mobile", "[Mobile] ", "Auth")]
    [InlineData("post", "/api/v1/auth/refresh", "mobile", "[Mobile] ", "Auth")]
    [InlineData("post", "/api/v1/auth/logout", "mobile", "[Mobile] ", "Auth")]
    [InlineData("post", "/api/v1/auth/web/login", "web", "[Web] ", "WebAuth")]
    [InlineData("post", "/api/v1/auth/web/refresh", "web", "[Web] ", "WebAuth")]
    [InlineData("post", "/api/v1/auth/web/logout", "web", "[Web] ", "WebAuth")]
    [InlineData("get", "/api/v1/auth/me", "shared", "[Dùng chung] ", "Auth")]
    public void Auth_operations_label_the_client_and_keep_the_generator_tag(
        string method, string path, string client, string prefix, string tag)
    {
        var operation = Spec.GetProperty("paths").GetProperty(path).GetProperty(method);

        Assert.Equal(client, operation.GetProperty("x-luxmap-client").GetString());
        Assert.StartsWith(prefix, operation.GetProperty("summary").GetString());
        Assert.Equal(tag, Assert.Single(operation.GetProperty("tags").EnumerateArray()).GetString());
    }

    [Fact]
    public void Business_operations_are_shared_without_a_summary_prefix()
    {
        var operation = Spec.GetProperty("paths").GetProperty("/api/v1/faults").GetProperty("get");

        Assert.Equal("shared", operation.GetProperty("x-luxmap-client").GetString());
        if (operation.TryGetProperty("summary", out var summary))
        {
            Assert.DoesNotContain("[Mobile]", summary.GetString() ?? string.Empty);
            Assert.DoesNotContain("[Web]", summary.GetString() ?? string.Empty);
            Assert.DoesNotContain("[Dùng chung]", summary.GetString() ?? string.Empty);
        }
    }

    /// <summary>
    /// Every business operation publishes the capability it requires and the roles it admits
    /// (Contract v1.7 section 2), exactly as <see cref="LuxMapPolicies.Matrix"/> has them.
    /// </summary>
    /// <remarks>
    /// Web and mobile hide buttons from these two fields. A spec that drifted from the pipeline would
    /// show a button the API then refuses, or hide one it would allow.
    /// </remarks>
    [Fact]
    public void Every_business_operation_publishes_its_capability_and_roles()
    {
        var checkedOps = 0;

        foreach (var path in Spec.GetProperty("paths").EnumerateObject())
        {
            // /auth issues tokens; /_ are the probe controllers this test assembly injects.
            if (path.Name.StartsWith("/api/v1/auth", StringComparison.Ordinal)
                || path.Name.StartsWith("/api/v1/_", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var operation in path.Value.EnumerateObject())
            {
                var where = $"{operation.Name.ToUpperInvariant()} {path.Name}";

                // LIGHT-CTRL 2b: a device endpoint has no capability (no role is a device) and names the Device scheme instead.
                if (path.Name.StartsWith("/api/v1/device/", StringComparison.Ordinal))
                {
                    Assert.False(operation.Value.TryGetProperty("x-luxmap-capability", out _), $"{where}: a device operation names a capability");
                    var schemes = operation.Value.GetProperty("security").EnumerateArray().SelectMany(requirement => requirement.EnumerateObject())
                        .Select(scheme => scheme.Name).ToArray();
                    Assert.Equal(["Device"], schemes);
                    continue;
                }

                // CITIZEN-QR P2b: the citizen's form is anonymous by design (D-R1) — no capability, no role, no scheme. Which routes
                // may be anonymous at all is pinned by AnonymousEndpointTests; this only keeps the spec from claiming otherwise.
                if (path.Name.StartsWith("/api/v1/public/", StringComparison.Ordinal))
                {
                    Assert.False(operation.Value.TryGetProperty("x-luxmap-capability", out _), $"{where}: a public operation names a capability");
                    Assert.False(operation.Value.TryGetProperty("security", out var requirements)
                        && requirements.EnumerateArray().Any(requirement => requirement.EnumerateObject().Any()), $"{where}: a public operation requires a scheme");
                    continue;
                }

                Assert.True(operation.Value.TryGetProperty("x-luxmap-capability", out var capability), $"{where}: no x-luxmap-capability");

                var roles = operation.Value.GetProperty("x-luxmap-roles").EnumerateArray().Select(role => role.GetString()).ToArray();
                var expected = LuxMapPolicies.Matrix[capability.GetString()!].Select(ContractEnum.ToDbValue).ToArray();
                Assert.Equal(expected, roles);
                checkedOps++;
            }
        }

        Assert.True(checkedOps >= 24, $"only {checkedOps} business operations found");
    }

    /// <summary>
    /// <c>POST /auth/register</c>, deprecated in Contract v1.7 (D-R11), is removed by BE-33a: a system
    /// admin creates accounts through <c>POST /admin/users</c>.
    /// </summary>
    [Fact]
    public void Self_registration_is_gone_and_admin_account_creation_is_published()
    {
        var paths = Spec.GetProperty("paths");
        Assert.False(paths.TryGetProperty("/api/v1/auth/register", out _));
        Assert.True(paths.GetProperty("/api/v1/admin/users").TryGetProperty("post", out _));
    }

    [Theory]
    [InlineData("FixtureStatus", new[] { "normal", "dim", "out", "unknown" })]
    [InlineData("SourceChannel", new[] { "cv", "iot", "field_report" })]
    [InlineData("DataSource", new[] { "field", "public_imagery", "calibration_rig", "simulated" })]
    [InlineData("FaultType", new[] { "lamp_out", "lamp_dim", "segment_outage", "node_offline", "runtime_decline", "voltage_anomaly", "current_anomaly", "iot_hardware_fault" })]
    [InlineData("RoadClass", new[] { "inter_commune", "inter_village" })]
    public void Enum_is_a_string_with_the_contract_values(string schemaName, string[] expected)
    {
        var schema = Schema(schemaName);

        Assert.Equal("string", schema.GetProperty("type").GetString());
        Assert.Equal(expected, schema.GetProperty("enum").EnumerateArray().Select(v => v.GetString()));

        // "integer" here would mean Swashbuckle described the enum numerically — WP6 would generate Int.
        Assert.NotEqual("integer", schema.GetProperty("type").GetString());
    }

    [Fact]
    public void All_twelve_contract_enums_are_published()
    {
        string[] expected =
        [
            "FixtureStatus", "PowerSource", "FixtureType", "FaultType", "FaultStatus", "Severity",
            "SourceChannel", "DataSource", "WorkOrderStatus", "NodeRole", "NodeStatus", "RoadClass",
        ];

        var schemas = Spec.GetProperty("components").GetProperty("schemas");
        foreach (var name in expected)
        {
            Assert.True(schemas.TryGetProperty(name, out _), $"Enum {name} is missing from the spec");
        }
    }

    [Fact]
    public void Instant_and_date_only_map_to_different_formats()
    {
        var properties = Schema("SchemaProbe").GetProperty("properties");

        Assert.Equal("date-time", properties.GetProperty("last_seen_at").GetProperty("format").GetString());
        Assert.Equal("date", properties.GetProperty("install_date").GetProperty("format").GetString());
        Assert.Equal("date", properties.GetProperty("warranty_expiry").GetProperty("format").GetString());

        Assert.Equal("string", properties.GetProperty("last_seen_at").GetProperty("type").GetString());
        Assert.Equal("string", properties.GetProperty("install_date").GetProperty("type").GetString());
    }

    [Fact]
    public void Schema_property_names_are_snake_case()
    {
        var names = Schema("SchemaProbe").GetProperty("properties")
            .EnumerateObject().Select(p => p.Name).ToArray();

        Assert.Contains("pole_id", names);
        Assert.Contains("fixture_status", names);
        Assert.Contains("near_sensitive_poi", names);
        Assert.Contains("last_seen_at", names);

        Assert.DoesNotContain("poleId", names);
        Assert.DoesNotContain("nearSensitivePoi", names);
    }

    [Fact]
    public void Bearer_security_scheme_is_declared()
    {
        var scheme = Spec.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");

        Assert.Equal("http", scheme.GetProperty("type").GetString());
        Assert.Equal("bearer", scheme.GetProperty("scheme").GetString());
        Assert.Equal("JWT", scheme.GetProperty("bearerFormat").GetString());
    }

    [Fact]
    public void Paths_use_the_resolved_api_v1_url_not_the_route_template()
    {
        var paths = Spec.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToArray();

        Assert.Contains(paths, path => path.StartsWith("/api/v1/", StringComparison.Ordinal));
        Assert.DoesNotContain(paths, path => path.Contains("{version}", StringComparison.Ordinal));
    }
    [Fact]
    public void Pole_photo_contract_has_required_multipart_ON_OFF_labels_and_manager_decision()
    {
        var path = "/api/v1/work-orders/{id}/pole-photos";
        var upload = Spec.GetProperty("paths").GetProperty(path).GetProperty("post");
        var form = upload.GetProperty("requestBody").GetProperty("content").GetProperty("multipart/form-data").GetProperty("schema");
        Assert.Equal(new[] { "captured_at", "client_op_id", "lat", "lng", "photo", "pole_id" },
            form.GetProperty("required").EnumerateArray().Select(x => x.GetString()!).Order(StringComparer.Ordinal));
        foreach (var code in new[] { "200", "201", "400", "404", "409", "413", "415", "503" })
            Assert.True(upload.GetProperty("responses").TryGetProperty(code, out _));
        var fields = Schema("PolePhotoItem").GetProperty("properties");
        Assert.Equal(new[] { "on", "off", "inconclusive" }, fields.GetProperty("cv_state").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        Assert.True(fields.GetProperty("cv_state").GetProperty("nullable").GetBoolean());
        Assert.DoesNotContain("classified_as", fields.EnumerateObject().Select(p => p.Name));
        var review = Spec.GetProperty("paths").GetProperty(path + "/{photo_id}/decision").GetProperty("post");
        Assert.Equal(LuxMap.Shared.Authorization.LuxMapPolicies.ReviewSurveys, review.GetProperty("x-luxmap-capability").GetString());
        Assert.Equal(new[] { "manager" }, review.GetProperty("x-luxmap-roles").EnumerateArray().Select(v => v.GetString()));
    }

    [Fact]
    public void Pole_photo_review_is_additive_assignee_only_and_has_literal_wire_fields()
    {
        const string path = "/api/v1/work-orders/{id}/pole-photos/{photo_id}/review";
        var review = Spec.GetProperty("paths").GetProperty(path).GetProperty("patch");
        Assert.Equal("cap:execute_work_orders", review.GetProperty("x-luxmap-capability").GetString());
        Assert.Equal(new[] { "field_engineer" }, review.GetProperty("x-luxmap-roles").EnumerateArray().Select(v => v.GetString()));
        foreach (var code in new[] { "200", "400", "401", "403", "404", "409" })
            Assert.True(review.GetProperty("responses").TryGetProperty(code, out _));
        var request = Schema("PolePhotoReviewRequest");
        Assert.Contains("final_cv_state", request.GetProperty("required").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal(new[] { "on", "off" }, request.GetProperty("properties").GetProperty("final_cv_state").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal(2000, request.GetProperty("properties").GetProperty("review_note").GetProperty("maxLength").GetInt32());
        var fields = Schema("PolePhotoItem").GetProperty("properties");
        Assert.Equal(new[] { "on", "off" }, fields.GetProperty("final_cv_state").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        foreach (var field in new[] { "final_cv_state", "review_note", "reviewed_by", "reviewed_at", "decision", "decided_by", "decided_at", "decision_note" })
            Assert.True(fields.GetProperty(field).GetProperty("nullable").GetBoolean());
    }

}
