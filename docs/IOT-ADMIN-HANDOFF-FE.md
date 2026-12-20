# IoT measurement fault: Engineer → Manager → Admin

## Workflow and permissions

1. BE detects an electrical anomaly and creates a `detected` Fault. Manager assigns an inspection to a Field Engineer.
2. Engineer submits `fault_present` with `diagnosis: "circuit_fault"` or `"iot_measurement_fault"`. Both conclusions go to Manager. Submission does **not** notify Admin or queue Admin mail.
3. Manager verifies the inspection. A circuit fault follows the repair work-order workflow. A measurement fault stays open awaiting Manager forwarding; verification alone does not send it to Admin.
4. Manager explicitly forwards the latest active measurement report. Admin notification, email outbox, report handoff fields and Fault handoff fields commit atomically. After handoff, Manager cannot reject the Fault.
5. Admin completes the forwarded report. An open Fault becomes `resolved`. A Fault already `rejected`, `resolved` or `verified` retains that status; the report still becomes `completed`.

## 1. Engineer submits findings (existing API)

`POST https://luxmap.com.vn/api/v1/work-orders/{workOrderId}/complete`

```json
{
  "report_note": "Đã kiểm tra bằng đồng hồ đối chứng.",
  "fault_outcomes": [
    {
      "fault_id": "FAULT-77483",
      "outcome": "fault_present",
      "diagnosis": "iot_measurement_fault",
      "diagnosis_note": "Dòng đo đối chứng đúng, INA226 báo sai."
    }
  ]
}
```

Use actual IDs returned by the system. The response is the existing work-order detail; `inspection_reports[]` contains `report_id`, `status: "pending_review"` and null `admin_reported_at`, `admin_reported_by`, `admin_report_note`.
For `fault_absent` or `inconclusive`, omit both diagnosis fields, including explicit null.

## 2. Manager verifies (existing API)

`POST https://luxmap.com.vn/api/v1/work-orders/{workOrderId}/verify`

Body: `{}` or the existing optional review note. This approves the submitted inspection, without completing the IoT Fault or forwarding it.

## 3. Manager forwards to Admin (new API)

`POST https://luxmap.com.vn/api/v1/iot/inspection-reports/{reportId}/report-to-admin`

```json
{
  "note": "Nhờ Admin kiểm tra và hiệu chuẩn INA226."
}
```

`note` is optional, at most 500 characters. Only Manager may call this operation in their commune scope.
Requires the report's inspection to be `verified`, its Fault to be open and the report to be the latest active conclusion `iot_measurement_fault`.
HTTP 200 returns `IotInspectionReportItem` (same shape as GET detail):

```json
{
  "report_id": "7d13c9ec-3d38-4df5-8bdd-88da2e8b63a1",
  "work_order_id": "WO-0091",
  "fault_id": "FAULT-77483",
  "revision": 1,
  "commune_id": "COM-002",
  "diagnosis": "iot_measurement_fault",
  "diagnosis_note": "Dòng đo đối chứng đúng, INA226 báo sai.",
  "status": "reported",
  "reported_by": "USR-0001",
  "reported_at": "2026-12-19T08:00:00Z",
  "server_id": "iot-server-01",
  "node_id": "NODE-040",
  "feeder_id": "FDR-014",
  "cabinet_id": "CAB-014",
  "anomaly_code": "current_drop",
  "superseded_at": null,
  "completed_at": null,
  "completed_by": null,
  "completion_note": null,
  "evidence_url": "/api/v1/work-orders/WO-0091/evidence",
  "admin_reported_at": "2026-12-19T08:05:00Z",
  "admin_reported_by": "USR-0002",
  "admin_report_note": "Nhờ Admin kiểm tra và hiệu chuẩn INA226."
}
```

This response is illustrative. IDs and timestamps are not a claim about VPS data. `reported_by` remains the Engineer; `admin_reported_by` identifies Manager. Sending the same report again returns the original handoff without duplicate audit, notification or mail.

## 4. Read reports and show actions

- `GET https://luxmap.com.vn/api/v1/iot/inspection-reports?page=1&page_size=20&fault_id={faultId}`
- `GET https://luxmap.com.vn/api/v1/iot/inspection-reports/{reportId}`
- `GET https://luxmap.com.vn/api/v1/faults/{faultId}` (refresh `allowed_actions` after forwarding/completion).

| Report status | Meaning |
| --- | --- |
| `pending_review` | Measurement conclusion submitted to Manager, not forwarded to Admin. |
| `reported` | Measurement report forwarded to Admin. Circuit reports retain their existing `reported` status and belong to Manager's circuit-repair workflow. |
| `completed` | Admin completed the measurement report. |
| `superseded` | Inspection was returned/cancelled; the report is historical. |

Manager reads scoped reports, Engineer reads reports under their accessible assigned work orders, Admin reads only forwarded/completed reports. An unforwarded report returns 404 for Admin. Existing list pagination and `work_order_id`, `fault_id`, `diagnosis`, `from`, `to` filters remain supported.

Show **Forward to Admin** only for Manager, latest active `iot_measurement_fault`, `pending_review`, and its inspection `verified`. Still handle 409 because the state may change concurrently. After handoff, show **Reject fault** only if the server returns `reject` in `allowed_actions`; direct rejection is blocked with `409 FAULT_REPORTED_TO_ADMIN`.

## 5. Admin completes (existing API, updated semantics)

`POST https://luxmap.com.vn/api/v1/iot/inspection-reports/{reportId}/complete`

```json
{
  "note": "Đã kiểm tra và hiệu chuẩn lại INA226."
}
```

Admin only; nonblank note, up to 2000 characters. HTTP 200 returns `IotInspectionReportItem` with `status: "completed"`, original handoff fields, `completed_at`, `completed_by`, `completion_note`.
Refresh the Fault: open → `resolved`, `allowed_actions: []`. Closed Faults retain their status and existing resolution metadata. Completion records `fault.admin_completed_*` even when the Fault was already closed. A repeat completion returns original timestamps and does not duplicate audit/notifications.

## Errors

| HTTP / code | Meaning / FE action |
| --- | --- |
| 400 `VALIDATION_FAILED` | Invalid note; use the field details. |
| 403 `ROLE_FORBIDDEN` | Wrong role. |
| 404 `IOT_INSPECTION_REPORT_NOT_FOUND` | Report outside scope, or not yet forwarded when accessed by Admin. |
| 409 `IOT_INSPECTION_REPORT_NOT_ALLOWED` | Inspection not verified, report obsolete/superseded, wrong diagnosis, or Fault not eligible for a new handoff. Refresh. |
| 409 `FAULT_ADMIN_NO_RECIPIENT` | No active Admin; nothing is committed. |
| 409 `FAULT_REPORTED_TO_ADMIN` | Fault rejection attempted after handoff. |

## Scheduling and recurrence

The latest active measurement conclusion excludes its Fault from automatic dispatch and scheduling suggestions while awaiting Manager review or Admin completion. Returning an inspection supersedes its report, allowing the existing inspection process to continue. A different inspection finding `fault_absent` cannot reject a Fault still awaiting this measurement review/handoff.

Admin completion does not count as sensor recovery. The diagnostic job must observe actual sustained recovery (existing 90-second rule). Continuous failure stays attached to the handled episode; after recovery and a new occurrence, BE creates a new `detected` Fault with a new ID.

## Historical data / deployment

Apply `AddIotInspectionManagerHandoff` before running this API build. It adds three nullable report fields and preserves old automatic handoffs proven by email outbox rows or completion. Legacy `admin_reported_by` remains null when no actual Manager forwarding was recorded.

The `iot_inspection_reconcile` job runs every minute in batches of 100. It backfills Fault Admin completion markers from completed, nonsuperseded measurement reports and resolves Faults still open, including the pattern reported for `FAULT-77483` / `WO-0091`. Already closed statuses stay unchanged. Each changed Fault has one system audit containing the report ID, prior/new state and original Admin/time. Re-running does not duplicate audit.

The job and migration only affect a database after deployment; local tests do not change VPS data. No manual rewriting of existing inspection outcomes, fault types or electrical history is performed.

The `AllowResolvedIotFaultRecurrence` migration changes the unique active-diagnostic index: resolved rows leave the active key only when both Admin completion and recovery are recorded. Open or continuously faulty rows remain protected. Apply both migrations. Downgrade to the former unique index can fail after multiple historical episodes exist; retain data and review rollback rather than deleting history.
