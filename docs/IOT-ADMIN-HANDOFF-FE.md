# IoT inspection handoff to Admin

## Flow

1. Field Engineer submits an inspection outcome with `diagnosis: "iot_measurement_fault"`. The transaction creates the report and queues notices and email for Admin. Email delivery retries do not delay the handoff.
2. While this report is active, Manager cannot reject the fault. Manager may still review the inspection work order through its existing actions. Verifying that work order leaves the fault awaiting Admin.
3. Admin completes the report. The report becomes `completed` and its fault becomes `resolved` in the same transaction. The operation records the Admin user and time and writes one audit event containing report and fault snapshots.
4. Repeating the completion request returns the original report without another notification or audit.

## Manager reads the fault

`GET https://luxmap.com.vn/api/v1/faults/{faultId}`

Read `fault_status`, `allowed_actions` and `inspection_reports`. Show the reject action only when `allowed_actions` contains `reject`.
An active report has diagnosis `iot_measurement_fault` and status `reported` or `completed`. A `superseded` report has been replaced by returning or cancelling its inspection and does not block rejection on its own.

Illustrative relevant fields while waiting for Admin:

```json
{
  "fault_status": "detected",
  "allowed_actions": ["confirm", "set_severity", "edit_note"]
}
```

The actual status and other allowed actions depend on the fault and its work orders. Use the API result.

## Rejection is enforced by BE

`PATCH https://luxmap.com.vn/api/v1/faults/{faultId}`

```json
{
  "fault_status": "rejected",
  "note": "Reason supplied by the Manager"
}
```

After handoff, HTTP 409 returns error code `FAULT_REPORTED_TO_ADMIN` with `details.fault_id` and the standard correlation ID. Refresh the fault after a conflict.
The existing direct hardware handoff through `/api/v1/faults/{faultId}/report-to-admin` also blocks Manager rejection.

## Admin completion

`POST https://luxmap.com.vn/api/v1/iot/inspection-reports/{reportId}/complete`

Use the GUID `report_id` from `inspection_reports` or `GET /api/v1/iot/inspection-reports?fault_id={faultId}`.

```json
{
  "note": "Đã kiểm tra và hiệu chuẩn lại INA226."
}
```

HTTP 200 keeps the existing `IotInspectionReportItem` response shape with `status: "completed"`, `completed_at`, `completed_by` and `completion_note`.
After success, refresh both the report and the fault. The fault has `fault_status: "resolved"` and `allowed_actions: []`. Display the Admin completion independently of the inspection work-order badge.

Only System Administrator can complete reports. Missing reports return 404, superseded reports or closed faults return 409. No new endpoint or schema field is introduced.

## Historical records

This change does not migrate already completed reports or reopen faults that were previously rejected or verified. The repair of historical inconsistent rows requires a separately reviewed data operation. The Admin completion endpoint still returns the original result for an already completed report.

## Verification checklist

- Before handoff an otherwise rejectable fault still permits rejection.
- After a measurement report is committed, `reject` disappears and direct PATCH returns 409.
- A circuit-fault report alone does not impose the Admin handoff restriction.
- Manager verifies inspection before or after Admin completion without rejecting the handed-off fault.
- Admin completion resolves the fault and preserves fault type and source.
- Completion retries preserve timestamps and do not duplicate audit or notifications.
- Superseded report completion fails with 409.
