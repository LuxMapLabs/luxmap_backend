#!/usr/bin/env python3
"""Copies the KEPT rows of the local development database into an empty, already-migrated target.

    export LUXMAP_TARGET_URL='postgresql://postgres.<ref>@<pooler-host>:5432/postgres?sslmode=verify-full&sslrootcert=/path/prod-ca-2021.crt'
    export PGPASSWORD='<target password>'          # or put it in the URL; it is never printed
    python3 scripts/copy_dev_to_supabase.py            # preflight + plan, writes NOTHING
    python3 scripts/copy_dev_to_supabase.py --apply    # copy in ONE transaction, then verify

Written for OPS-SUPABASE (decisions D-1..D-7 in .ai/results/OPS-SUPABASE-p1.md, 01/10/2026): option A,
"migrate the target, then copy filtered data". Run it from the separate deploy workspace (D-6), with the
local API and every test run stopped (D-7) so the source does not move under the copy.

WHAT IS KEPT. Communes COM-070 (FO-26 mock), COM-001 Phường Long Phước and COM-002 Phường Long Bình; the
four seed accounts with their password hashes; every business row of those communes, with its own ids
(POLE-0047 stays POLE-0047). Survey sessions, their processing records and work-order photos come with their
commune; the photo and video BYTES live in MinIO and are not copied here. WHAT IS LEFT BEHIND: test communes and accounts that integration runs left
in luxmap_dev, every refresh token (everyone signs in again), the EF migration history (the target has
its own) and PostGIS's spatial_ref_sys (the extension provides it).

WHY IT REFUSES rather than adapts. The target must carry exactly the source's migration history and be
empty: copying into a half-filled database or a different schema is how ids collide or columns land in
the wrong place. A table that exists in the source but is not in the plan below stops the run — a new
table must be added here on purpose, not skipped by default. The FK order of the plan is checked against
the source catalogue before anything is read, because the target's foreign keys are not deferrable.

Both sessions run with client encoding UTF8, DateStyle ISO and time zone UTC, and every COPY names its
encoding: inherited PGCLIENTENCODING or DateStyle would otherwise turn Vietnamese names or day/month into
something else while COPY still reports success. Before COMMIT, every table's CONTENT is compared with
the source — an md5 over the text of each row, sorted with the "C" collation so the two servers'
collations cannot reorder it — and any difference aborts the whole transaction. Equal counts prove
nothing about the rows themselves.

A remote target must use sslmode=verify-full with a CA (D-3); only localhost, for rehearsals, may skip TLS.
Inherited PG* variables are dropped so a PGHOSTADDR or PGSSLMODE left in the shell cannot redirect or
weaken the connection. PostgreSQL errors are printed terse, without DETAIL/CONTEXT: a rejected app_user
row would otherwise be echoed whole — password hash included — into the terminal.

Sequences are set to the SOURCE's current value (D-5): ids already handed out — in a browser, a phone's
offline queue, a screenshot — are never issued again for a different row.
"""

import argparse
import os
import re
import subprocess
import sys
import tempfile
from pathlib import Path
from urllib.parse import parse_qs, unquote, urlparse

KEEP_COMMUNES = ("COM-070", "COM-001", "COM-002")
SEED_USERS = ("admin", "agency", "engineer", "crew")

IN_COMMUNES = f"commune_id IN ({', '.join(repr(c) for c in KEEP_COMMUNES)})"
IN_USERS = f"username IN ({', '.join(repr(u) for u in SEED_USERS)})"

KEPT_SWEEPS = f"sweep_id IN (SELECT sweep_id FROM public.survey_sweep WHERE {IN_COMMUNES})"
KEPT_RUNS = f"run_id IN (SELECT run_id FROM public.survey_processing_run WHERE {IN_COMMUNES})"

# CITIZEN-QR: ONE definition of each kept set, so a child never copies rows whose parent was left out (Codex review P2b #9).
COPIED_USERS = f"(SELECT user_id FROM public.app_user WHERE {IN_USERS})"
QR_KEPT = (f"{IN_COMMUNES} AND created_by IN {COPIED_USERS} AND (revoked_by IS NULL OR revoked_by IN {COPIED_USERS})")
# PP-4: operational photos may be in a different commune from the parent work order.
POLE_PHOTO_KEPT = (f"{IN_COMMUNES} AND uploaded_by IN {COPIED_USERS}"
                   f" AND (decided_by IS NULL OR decided_by IN {COPIED_USERS})"
                   f" AND (reviewed_by IS NULL OR reviewed_by IN {COPIED_USERS})"
                   f" AND (withdrawn_by IS NULL OR withdrawn_by IN {COPIED_USERS})"
                   f" AND (video_viewed_by IS NULL OR video_viewed_by IN {COPIED_USERS})"
                   f" AND pole_id IN (SELECT pole_id FROM public.pole WHERE {IN_COMMUNES})"
                   f" AND work_order_id IN (SELECT work_order_id FROM public.work_order WHERE {IN_COMMUNES})")

FAULT_KEPT = (f"{IN_COMMUNES} AND (origin_pole_photo_id IS NULL OR origin_pole_photo_id IN "
              f"(SELECT photo_id FROM public.work_order_pole_photo WHERE {POLE_PHOTO_KEPT}))")
REPORT_KEPT = (f"{IN_COMMUNES} AND (decided_by IS NULL OR decided_by IN {COPIED_USERS})"
               f" AND (fault_id IS NULL OR fault_id IN (SELECT fault_id FROM public.fault WHERE {FAULT_KEPT}))")
SUBMISSION_KEPT = (f"{IN_COMMUNES} AND report_id IN (SELECT report_id FROM public.citizen_report WHERE {REPORT_KEPT})"
                   f" AND qr_id IN (SELECT qr_id FROM public.qr_code WHERE {QR_KEPT})")


# (table, row filter, ORDER BY). Order = foreign-key order; checked against the catalogue at runtime.
# Survey tables (BE-15, added 04/10/2026) follow the chain sweep -> run -> pass/frame -> observation -> history;
# pole_current_status and fault now point INTO that chain, so they come after it.
# LUX-BASELINE: the lux readings copied (the lux_reading row of PLAN below uses the same condition).
LUX_KEPT = (f"{IN_COMMUNES} AND (photo_id IS NULL OR photo_id IN "
            f"(SELECT photo_id FROM public.work_order_pole_photo WHERE {POLE_PHOTO_KEPT}))")

PLAN = [
    ("administrative_unit", IN_COMMUNES, "commune_id"),
    ("app_user", IN_USERS, "user_id"),
    ("app_user_commune", f"{IN_COMMUNES} AND user_id IN (SELECT user_id FROM public.app_user WHERE {IN_USERS})",
     "user_id, commune_id"),
    # A global registry of versions, no commune: kept whole — every run, and since BE-34 every device's firmware, cites it — except
    # what a system admin registered by hand when that admin is not copied (created_by is a RESTRICT key to app_user). Before
    # iot_node, whose firmware_version_id points here.
    ("artifact_version", f"created_by IS NULL OR created_by IN {COPIED_USERS}", "version_id"),
    ("road_segment", IN_COMMUNES, "segment_id"),
    # CABINET: feeder and iot_node point at the cabinet, so it comes before both.
    ("electrical_cabinet", IN_COMMUNES, "cabinet_id"),
    ("feeder", IN_COMMUNES, "feeder_id"),
    ("pole", IN_COMMUNES, "pole_id"),
    ("pole_asset_photo", f"{IN_COMMUNES} AND uploaded_by IN {COPIED_USERS} AND (deleted_by IS NULL OR deleted_by IN {COPIED_USERS}) AND pole_id IN (SELECT pole_id FROM public.pole WHERE {IN_COMMUNES})", "created_at, length(photo_id), photo_id"),
    ("cabinet_asset_photo", f"{IN_COMMUNES} AND uploaded_by IN {COPIED_USERS} AND (deleted_by IS NULL OR deleted_by IN {COPIED_USERS}) AND cabinet_id IN (SELECT cabinet_id FROM public.electrical_cabinet WHERE {IN_COMMUNES})", "created_at, length(photo_id), photo_id"),
    ("fixture", IN_COMMUNES, "fixture_id"),
    ("fixture_runtime_binding", IN_COMMUNES, "id"),
    ("fixture_runtime_sample", IN_COMMUNES, "feeder_id, sample_key"),
    ("fixture_runtime_cursor", IN_COMMUNES, "feeder_id"),
    ("iot_node_identity", IN_COMMUNES, "node_id"),
    ("iot_node", IN_COMMUNES, "node_id"),
    ("iot_diagnostic_state", IN_COMMUNES, "node_id"),
    # BE-34: a device's firmware changes, append-only; holds the device and the registry with RESTRICT.
    ("iot_node_firmware", IN_COMMUNES, "change_id"),
    ("feeder_control", IN_COMMUNES, "feeder_id"),
    # LIGHT-CTRL 2b: requested_by is a RESTRICT key to app_user, so only the presses of the accounts copied above; a command
    # follows its request. Newest-first is a read order — copy by seq so the identity column's order survives.
    ("lighting_request", f"{IN_COMMUNES} AND requested_by IN (SELECT user_id FROM public.app_user WHERE {IN_USERS})",
     "requested_at, request_id"),
    ("lighting_command", f"{IN_COMMUNES} AND request_id IN (SELECT request_id FROM public.lighting_request WHERE "
     f"{IN_COMMUNES} AND requested_by IN (SELECT user_id FROM public.app_user WHERE {IN_USERS}))", "seq"),
    # CITIZEN-QR P2a: created_by / revoked_by are RESTRICT keys to app_user, so only codes the copied accounts issued (and,
    # when revoked, revoked). The code column carries what is printed on the pole — the target must be as trusted as the source.
    ("qr_code", QR_KEPT, "created_at, length(qr_id), qr_id"),
    ("fault_cluster", IN_COMMUNES, "cluster_id"),
    # A follow-up work order points at its parent and root: roots first, then by creation time.
    ("work_order", IN_COMMUNES, "root_work_order_id IS NOT NULL, created_at, work_order_id"),
    ("work_order_asset_target", f"{IN_COMMUNES}"
     f" AND work_order_id IN (SELECT work_order_id FROM public.work_order WHERE {IN_COMMUNES})"
     f" AND (cabinet_id IS NULL OR cabinet_id IN (SELECT cabinet_id FROM public.electrical_cabinet WHERE {IN_COMMUNES}))"
     f" AND (node_id IS NULL OR node_id IN (SELECT node_id FROM public.iot_node_identity WHERE {IN_COMMUNES}))",
     "work_order_id, position"),
    # C history: omit visits by accounts outside the selected account set (never invent attribution).
    # Retained identities keep deleted-device history in the copy; active iot_node is deliberately not joined.
    ("asset_maintenance", f"{IN_COMMUNES} AND performed_by IN {COPIED_USERS}"
     f" AND (cabinet_id IS NULL OR cabinet_id IN (SELECT cabinet_id FROM public.electrical_cabinet WHERE {IN_COMMUNES}))"
     f" AND (node_id IS NULL OR node_id IN (SELECT node_id FROM public.iot_node_identity WHERE {IN_COMMUNES}))"
     f" AND (pole_id IS NULL OR pole_id IN (SELECT pole_id FROM public.pole WHERE {IN_COMMUNES}))"
     f" AND (work_order_id IS NULL OR work_order_id IN (SELECT work_order_id FROM public.work_order WHERE {IN_COMMUNES}))",
     "created_at, length(maintenance_id), maintenance_id"),
    ("feeder_repair_period", IN_COMMUNES, "id"),
    ("survey_recurring_schedule", IN_COMMUNES, "created_at, length(schedule_id), schedule_id"),
    ("survey_recurring_occurrence", IN_COMMUNES, "schedule_id, scheduled_date"),
    ("work_order_fixture_change", IN_COMMUNES, "work_order_id, pole_id"),
    ("work_order_segment", IN_COMMUNES, "work_order_id, position"),
    # WO-POLE-GPS: the poles of a pole_gps_update order (with what the engineer reported) and the PDFs handed over. Same
    # communes as their order; the PDF bytes live in luxmap-evidence and are not copied by this script (no object is).
    ("work_order_pole_target", IN_COMMUNES, "work_order_id, position"),
    ("work_order_attachment", IN_COMMUNES, "uploaded_at, length(attachment_id), attachment_id"),
    # BE-26: "already reported overdue for this due date" — copied so the target does not tell everyone again.
    ("work_order_overdue_notice", IN_COMMUNES, "work_order_id, due_date"),
    # survey_sweep <-> survey_processing_run is a CYCLE (accepted_run_id one way, sweep_id the other); see TWO_PASS.
    ("survey_sweep", IN_COMMUNES, "sweep_id"),
    ("survey_raw_file", KEPT_SWEEPS, "sweep_id, kind"),
    ("survey_video_clip", KEPT_SWEEPS, "clip_id"),
    ("survey_gps_sample", KEPT_SWEEPS, "sweep_id, sample_no"),
    ("survey_lux_sample", KEPT_SWEEPS, "sweep_id, sample_no"),
    ("survey_processing_run", f"{IN_COMMUNES} AND {KEPT_SWEEPS}", "run_id"),
    ("survey_frame", KEPT_SWEEPS, "frame_id"),
    ("detection", KEPT_RUNS, "detection_id"),
    ("survey_pass", KEPT_RUNS, "pass_id"),
    ("luminance_baseline", IN_COMMUNES, "baseline_id"),
    ("pole_observation", f"{IN_COMMUNES} AND {KEPT_RUNS}", "observation_id"),
    ("baseline_member", f"baseline_id IN (SELECT baseline_id FROM public.luminance_baseline WHERE {IN_COMMUNES})",
     "baseline_id, observation_id"),
    ("luminance_history", f"{IN_COMMUNES} AND {KEPT_RUNS}", "sweep_id, pole_id"),
    ("pole_current_status", IN_COMMUNES, "pole_id"),
    ("work_order_pole_photo", POLE_PHOTO_KEPT, "captured_at, uploaded_at, length(photo_id), photo_id"),
    # LUX-PHOTO: a reading may name the photo it was taken with (composite RESTRICT key), so it follows the photos and keeps
    # only links to photos copied above, the same way FAULT_KEPT treats origin_pole_photo_id.
    ("lux_reading", LUX_KEPT, "lux_id"),
    # LUX-BASELINE: raw windows, stationary baselines and verdicts follow the readings copied above (all RESTRICT).
    ("lux_reading_sample", f"lux_id IN (SELECT lux_id FROM public.lux_reading WHERE {LUX_KEPT})", "lux_id, seq"),
    ("stationary_baseline", IN_COMMUNES, "baseline_id"),
    ("stationary_baseline_member", f"baseline_id IN (SELECT baseline_id FROM public.stationary_baseline WHERE {IN_COMMUNES}) "
     f"AND lux_id IN (SELECT lux_id FROM public.lux_reading WHERE {LUX_KEPT})", "baseline_id, lux_id"),
    ("lux_evaluation", f"{IN_COMMUNES} AND lux_id IN (SELECT lux_id FROM public.lux_reading WHERE {LUX_KEPT})", "lux_id"),
    ("fault", FAULT_KEPT, "fault_id"),
    ("work_order_fault", f"{IN_COMMUNES} AND fault_id IN (SELECT fault_id FROM public.fault WHERE {FAULT_KEPT})",
     "work_order_id, fault_id"),
    ("iot_inspection_report", f"{IN_COMMUNES} AND fault_id IN (SELECT fault_id FROM public.fault WHERE {FAULT_KEPT})", "report_id"),
    ("iot_inspection_mail", f"{IN_COMMUNES} AND report_id IN (SELECT report_id FROM public.iot_inspection_report WHERE {IN_COMMUNES} AND fault_id IN (SELECT fault_id FROM public.fault WHERE {FAULT_KEPT}))", "report_id, recipient_id"),
    ("repair_evidence", f"{IN_COMMUNES} AND (fault_id IS NULL OR fault_id IN (SELECT fault_id FROM public.fault WHERE {FAULT_KEPT}))",
     "evidence_id"),
    # POLE-GPS-PHOTO PGP-4: the photo copy ledger follows its evidence photo and, when copied, the pole asset photo (both RESTRICT).
    ("work_order_photo_copy", f"{IN_COMMUNES} AND evidence_id IN (SELECT evidence_id FROM public.repair_evidence WHERE {IN_COMMUNES} "
     f"AND (fault_id IS NULL OR fault_id IN (SELECT fault_id FROM public.fault WHERE {FAULT_KEPT}))) AND (photo_id IS NULL OR photo_id IN "
     f"(SELECT photo_id FROM public.pole_asset_photo WHERE {IN_COMMUNES} AND uploaded_by IN {COPIED_USERS} "
     f"AND (deleted_by IS NULL OR deleted_by IN {COPIED_USERS})))", "decided_at, length(evidence_id), evidence_id"),
    # CITIZEN-QR P2b: report → submission → photo (all RESTRICT). A report may point at a fault and its decider, so it follows
    # fault and the copied accounts; submissions follow their report and code; photos have no commune and go by their submission.
    ("citizen_report", REPORT_KEPT, "created_at, length(report_id), report_id"),
    ("citizen_submission", SUBMISSION_KEPT, "received_at, length(submission_id), submission_id"),
    ("citizen_photo", f"submission_id IN (SELECT submission_id FROM public.citizen_submission WHERE {SUBMISSION_KEPT})",
     "received_at, length(photo_id), photo_id"),
    ("audit_event", IN_COMMUNES, "audit_id"),
    # BE-27: only the notices of the accounts copied above — recipient_user_id is a RESTRICT key to app_user.
    ("notification", f"{IN_COMMUNES} AND recipient_user_id IN (SELECT user_id FROM public.app_user WHERE {IN_USERS})",
     "notification_id"),
]

# Foreign keys that close a cycle. The child is copied FIRST with these columns replaced by values that
# satisfy its CHECKs without the parent ("not reviewed yet"), and restored from the source right after the
# parent table is in — inside the same transaction, before the md5 check, so the end state is the source's.
# ck_survey_sweep_review ties status = 'accepted' to accepted_run_id NOT NULL and both review fields, so an
# accepted sweep goes in as awaiting_review and becomes accepted again once its run exists.
TWO_PASS = {
    "survey_sweep": {
        "parent": "survey_processing_run",
        "when": "status = 'accepted'",
        "first": {"status": "'awaiting_review'", "accepted_run_id": "NULL", "reviewed_by": "NULL",
                  "reviewed_at": "NULL", "review_note": "NULL", "review_client_op_id": "NULL",
                  "review_request_hash": "NULL"},
    },
}
SKIPPED = {
    "refresh_token": "phiên đăng nhập — mọi người đăng nhập lại (D-5)",
    "account_token": "link mời / đặt lại mật khẩu trong email (BE-33a) — gắn với WEB_APP_BASE_URL của nguồn; gửi lại ở đích",
    "scheduled_job": "lịch và lease của job nền (BE-26) — đích tự tạo dòng lúc khởi động; chép sang sẽ mang theo lease của nguồn",
    "sync_operation": "bộ nhớ gửi lại của hàng chờ offline (BE-43) — điện thoại trỏ vào máy chủ nguồn không đẩy hàng chờ sang đích",
    "storage_reconciliation": "kết quả đối chiếu object của bucket NGUỒN (BE-35) — đích tự đối chiếu ở lượt job đầu tiên",
    "storage_alert": "đợt đĩa đầy của máy NGUỒN (BE-35) — đĩa đích khác, chép sang sẽ chặn thư cảnh báo của đích",
    "system_setting": "cấu hình của máy NGUỒN (BE-33) — migration ở đích seed giá trị mặc định; Quản trị đích tự đặt lại",
    "system_setting_change": "lịch sử đổi cấu hình của NGUỒN (BE-33) — không khớp giá trị ở đích, và trỏ tới Quản trị của nguồn",
    "report_dispatch": "thư báo cáo đang chờ / đã gửi của NGUỒN (REPORT-SCHEDULE) — chép sang thì đích gửi lại thư",
    "report_delivery": "người nhận của các thư trên — đi cùng report_dispatch",
    "report_schedule": "lịch gửi báo cáo tự động — Quản lý ở đích tự bật, để hai máy không cùng gửi",
    "__ef_migrations_history": "đích có lịch sử riêng do migration ghi",
    "spatial_ref_sys": "bảng của PostGIS, extension ở đích tự có",
}


# Fixed for BOTH sessions: an inherited setting must not change how text, dates or times are read.
SESSION = {"PGCLIENTENCODING": "UTF8", "PGDATESTYLE": "ISO", "PGTZ": "UTC"}


LOCAL_HOSTS = ("localhost", "127.0.0.1", "::1")


class Refused(Exception):
    pass


def terse(stderr: str) -> str:
    """Error text without DETAIL/CONTEXT/HINT lines, which can carry whole rows of data."""
    return "\n".join(line for line in stderr.strip().splitlines()
                     if not line.lstrip().startswith(("DETAIL:", "CONTEXT:", "HINT:")))


def target_env() -> dict:
    url = os.environ.get("LUXMAP_TARGET_URL")
    if not url:
        raise Refused("Thiếu LUXMAP_TARGET_URL (chuỗi postgresql://… của DB đích).")
    parts = urlparse(url)
    if parts.scheme not in ("postgresql", "postgres") or not parts.hostname:
        raise Refused("LUXMAP_TARGET_URL phải có dạng postgresql://user@host:port/db?sslmode=…")
    query = {k: v[-1] for k, v in parse_qs(parts.query).items()}
    if parts.hostname not in LOCAL_HOSTS:
        if query.get("sslmode") != "verify-full":
            raise Refused("đích không phải localhost phải dùng sslmode=verify-full (D-3)")
        cert = query.get("sslrootcert")
        if not cert or (cert != "system" and not Path(cert).is_file()):
            raise Refused("verify-full cần sslrootcert trỏ tới file chứng chỉ CA có thật của project")
    password = unquote(parts.password) if parts.password else os.environ.get("PGPASSWORD")
    # Every inherited PG* variable goes: only what this URL says may shape the connection.
    env = {k: v for k, v in os.environ.items() if not k.startswith("PG")}
    env.update(PGHOST=parts.hostname, PGPORT=str(parts.port or 5432),
               PGDATABASE=unquote(parts.path.lstrip("/") or "postgres"), PGUSER=unquote(parts.username or ""))
    if password:
        env["PGPASSWORD"] = password
    for key, var in (("sslmode", "PGSSLMODE"), ("sslrootcert", "PGSSLROOTCERT")):
        if key in query:
            env[var] = query[key]
    return env | SESSION


class Db:
    def __init__(self, name: str, argv: list[str], env: dict | None = None):
        self.name, self.argv, self.env = name, argv, env

    def run(self, sql: str = "", *, script: str | None = None) -> str:
        argv = [*self.argv, "-X", "-q", "-v", "ON_ERROR_STOP=1", "-v", "VERBOSITY=terse"]
        argv += ["-f", script] if script else ["-At", "-F", "\t", "-c", sql]
        result = subprocess.run(argv, env=self.env, capture_output=True, text=True, encoding="utf-8")
        if result.returncode != 0:
            raise Refused(f"{self.name}: {terse(result.stderr)}")
        return result.stdout

    def copy_out(self, sql: str) -> bytes:
        """COPY … TO STDOUT as raw bytes, so no locale ever decodes or re-encodes the data."""
        result = subprocess.run([*self.argv, "-X", "-q", "-v", "ON_ERROR_STOP=1", "-v", "VERBOSITY=terse",
                                 "-c", sql], env=self.env, capture_output=True)
        if result.returncode != 0:
            raise Refused(f"{self.name}: {terse(result.stderr.decode('utf-8', 'replace'))}")
        return result.stdout

    def rows(self, sql: str) -> list[list[str]]:
        return [line.split("\t") for line in self.run(sql).splitlines() if line]

    def scalar(self, sql: str) -> str:
        return self.run(sql).strip()


def digest_sql(table: str, cols: str, where: str | None) -> str:
    """md5 over every row's text, sorted under the "C" collation so server collations cannot differ."""
    filtered = f" WHERE {where}" if where else ""
    return (f"SELECT md5(coalesce(string_agg(r, E'\\n' ORDER BY r COLLATE \"C\"), '')) "
            f"FROM (SELECT ROW({cols})::text AS r FROM public.{table}{filtered}) AS rows")


def restore_lines(src: "Db", child: str, tmp: Path) -> list[str]:
    """Second pass of TWO_PASS: put back the deferred columns of the child, from the source, by primary key."""
    spec = TWO_PASS[child]
    where = next(filt for table, filt, _ in PLAN if table == child)
    key = src.scalar(
        "SELECT a.attname FROM pg_index i JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = ANY(i.indkey) "
        f"WHERE i.indrelid = 'public.{child}'::regclass AND i.indisprimary")
    deferred = list(spec["first"])
    cols = ", ".join(f'"{c}"' for c in [key, *deferred])
    data = tmp / f"{child}.restore.copy"
    data.write_bytes(src.copy_out(f"COPY (SELECT {cols} FROM public.{child} WHERE ({where}) AND {spec['when']} "
                                  f'ORDER BY "{key}") TO STDOUT WITH (ENCODING \'UTF8\')'))
    stage = f"restore_{child}"
    targets = ", ".join('"%s"' % c for c in deferred)
    values = ", ".join('s."%s"' % c for c in deferred)
    return [
        f"CREATE TEMP TABLE {stage} ON COMMIT DROP AS SELECT {cols} FROM public.{child} WITH NO DATA;",
        f"\\copy {stage} ({cols}) FROM '{data}' WITH (ENCODING 'UTF8')",
        f'UPDATE public.{child} AS t SET ({targets}) = ({values}) FROM {stage} AS s WHERE t."{key}" = s."{key}";',
    ]


def unsafe_sequences(states: dict[str, tuple[int, bool]], maxima: dict[str, int]) -> list[str]:
    """Sequences whose NEXT value would hand out an id that a kept row already has."""
    problems = []
    for name, top in maxima.items():
        last, called = states[name]
        following = last + 1 if called else last
        if following <= top:
            problems.append(f"{name}: lần cấp kế tiếp {following} ≤ ID lớn nhất đang giữ {top}")
    return problems


def check_sequences(src: Db) -> dict[str, tuple[int, bool]]:
    """Reads every sequence and refuses a source that would reissue a kept id (D-5 keeps its value)."""
    owners = {}  # sequence -> (table, column), from the catalogue rather than a hand-kept list
    for table, column, default in src.rows(
            "SELECT c.relname, a.attname, pg_get_expr(d.adbin, d.adrelid) FROM pg_attrdef d "
            "JOIN pg_class c ON c.oid = d.adrelid JOIN pg_attribute a ON a.attrelid = d.adrelid AND a.attnum = d.adnum "
            "WHERE c.relnamespace = 'public'::regnamespace AND pg_get_expr(d.adbin, d.adrelid) LIKE '%nextval(%'"):
        if found := re.search(r"nextval\('([a-z0-9_]+)'", default):
            owners[found.group(1)] = (table, column)
    for table, column, sequence in src.rows(
            "SELECT table_name, column_name, pg_get_serial_sequence('public.' || table_name, column_name) "
            "FROM information_schema.columns WHERE table_schema = 'public' AND is_identity = 'YES'"):
        owners[sequence.removeprefix("public.")] = (table, column)

    states = {}
    for (name,) in src.rows("SELECT sequencename FROM pg_sequences WHERE schemaname = 'public' ORDER BY 1"):
        last, called = src.rows(f"SELECT last_value, is_called FROM public.{name}")[0]
        states[name] = (int(last), called == "t")
    where = {table: filt for table, filt, _ in PLAN}
    maxima = {}
    for name, (table, column) in owners.items():
        if table in where and name in states:
            maxima[name] = int(src.scalar(
                f"SELECT coalesce(max(substring({column}::text from '[0-9]+$')::bigint), 0) "
                f"FROM public.{table} WHERE {where[table]}"))
    if problems := unsafe_sequences(states, maxima):
        raise Refused("sequence ở nguồn sẽ cấp lại ID đã có — đẩy sequence nguồn lên trước khi chép: "
                      + "; ".join(problems))
    print(f"sequence: {len(maxima)} cái kiểm, đều cấp tiếp trên ID lớn nhất đang giữ")
    return states


def preflight(src: Db, dst: Db, source_db: str = "luxmap_dev") -> dict[str, list[str]]:
    if (dbname := src.scalar("SELECT current_database()")) != source_db:
        raise Refused(f"nguồn là {dbname!r}, không phải {source_db}")
    where, user, superuser = dst.rows("SELECT current_database(), current_user, "
                                      "(SELECT rolsuper FROM pg_roles WHERE rolname = current_user)")[0]
    print(f"đích: database {where}, user {user}, superuser {superuser}")

    history = "SELECT migration_id FROM public.__ef_migrations_history ORDER BY migration_id"
    src_history, dst_history = src.run(history).split(), dst.run(history).split()
    if src_history != dst_history:
        missing = sorted(set(src_history) - set(dst_history))
        raise Refused(f"lịch sử migration khác nhau (đích {len(dst_history)}, nguồn {len(src_history)}; "
                      f"đích thiếu {missing[:3]}…) — chạy `dotnet ef database update` ở đích trước")
    print(f"migration: {len(src_history)} khớp nhau, mới nhất {src_history[-1]}")
    postgis = dst.scalar("SELECT extnamespace::regnamespace FROM pg_extension WHERE extname = 'postgis'")
    if not postgis:
        raise Refused("đích chưa có PostGIS")
    print(f"PostGIS ở đích: schema {postgis}")

    tables = set(src.run("SELECT tablename FROM pg_tables WHERE schemaname = 'public'").split())
    planned = [t for t, _, _ in PLAN]
    if unplanned := sorted(tables - set(planned) - set(SKIPPED)):
        raise Refused(f"bảng chưa có trong kế hoạch: {unplanned} — thêm vào PLAN có chủ đích")
    position = {t: i for i, t in enumerate(planned)}
    for child, parent in src.rows(
            "SELECT c.conrelid::regclass::text, c.confrelid::regclass::text FROM pg_constraint c "
            "WHERE c.contype = 'f' AND c.connamespace = 'public'::regnamespace"):
        child, parent = child.removeprefix("public."), parent.removeprefix("public.")
        if TWO_PASS.get(child, {}).get("parent") == parent:
            continue  # the cycle edge, restored after the parent (TWO_PASS)
        if child in position and parent != child and position.get(parent, -1) >= position[child]:
            raise Refused(f"thứ tự khoá ngoại sai: {child} trỏ tới {parent} nhưng {parent} không đứng trước")

    # BE-34 (Codex P2 review P1): a firmware a NON-copied admin registered is left out of artifact_version (created_by is RESTRICT),
    # but a kept device or history row may cite it — the COPY would then die on a foreign key half-way. Refuse up front, by name.
    orphaned = src.run(
        f"SELECT DISTINCT v.version_id FROM public.artifact_version v WHERE NOT (v.created_by IS NULL OR v.created_by IN {COPIED_USERS})"
        f" AND (v.version_id IN (SELECT firmware_version_id FROM public.iot_node WHERE {IN_COMMUNES})"
        f" OR v.version_id IN (SELECT firmware_version_id FROM public.iot_node_firmware WHERE {IN_COMMUNES}))").split()
    if orphaned:
        raise Refused(f"artifact_version {orphaned} do Quản trị KHÔNG được chép đăng ký, nhưng thiết bị được chép đang trỏ tới —"
                      f" chép thêm tài khoản đó hoặc để thiết bị báo firmware ở đích")

    columns = {}
    for table in planned:
        query = ("SELECT column_name FROM information_schema.columns WHERE table_schema = 'public' "
                 f"AND table_name = '{table}' AND is_generated = 'NEVER' ORDER BY ordinal_position")
        cols, dst_cols = src.run(query).split(), dst.run(query).split()
        if sorted(cols) != sorted(dst_cols):
            raise Refused(f"{table}: cột ở nguồn và đích khác nhau")
        if (count := int(dst.scalar(f"SELECT count(*) FROM public.{table}"))) != 0:
            raise Refused(f"{table} ở đích đã có {count} dòng — script chỉ chép vào đích rỗng")
        columns[table] = cols
    return columns


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--apply", action="store_true", help="chép thật; thiếu cờ này chỉ kiểm và in kế hoạch")
    parser.add_argument("--container", default="luxmap_postgres")
    parser.add_argument("--user", default="luxmap")
    parser.add_argument("--source-db", default="luxmap_dev",
                        help="REHEARSAL ONLY: another local database as the source; refused unless the target is localhost")
    args = parser.parse_args()

    try:
        session = [arg for key, value in SESSION.items() for arg in ("-e", f"{key}={value}")]
        target = target_env()
        if args.source_db != "luxmap_dev" and target.get("PGHOST") not in LOCAL_HOSTS:
            raise Refused("--source-db chỉ dùng để diễn tập với đích localhost")
        src = Db("nguồn", ["docker", "exec", "-i", *session, args.container, "psql", "-U", args.user,
                           "-d", args.source_db])
        dst = Db("đích", ["psql"], target)
        columns = preflight(src, dst, args.source_db)

        print("\nkế hoạch (bảng: giữ / bỏ lại):")
        expected = {}
        for table, where, _ in PLAN:
            kept = int(src.scalar(f"SELECT count(*) FROM public.{table} WHERE {where}"))
            total = int(src.scalar(f"SELECT count(*) FROM public.{table}"))
            expected[table] = kept
            print(f"  {table:22} {kept:6} / {total - kept}")
        for table, why in SKIPPED.items():
            print(f"  {table:22} bỏ qua — {why}")
        values = {name: [str(last), "t" if called else "f"] for name, (last, called) in check_sequences(src).items()}
        if not args.apply:
            print("\nChưa ghi gì. Thêm --apply để chép.")
            return 0

        with tempfile.TemporaryDirectory(prefix="luxmap-copy-") as tmp:  # holds password hashes: 0700, removed after
            lines, checks = ["BEGIN;"], []
            restore_after = {spec["parent"]: child for child, spec in TWO_PASS.items()}
            for table, where, order in PLAN:
                cols = ", ".join(f'"{c}"' for c in columns[table])
                select = cols
                if spec := TWO_PASS.get(table):
                    select = ", ".join(f'CASE WHEN {spec["when"]} THEN {spec["first"][c]} ELSE "{c}" END'
                                       if c in spec["first"] else f'"{c}"' for c in columns[table])
                data = Path(tmp) / f"{table}.copy"
                data.write_bytes(src.copy_out(f"COPY (SELECT {select} FROM public.{table} WHERE {where} "
                                              f"ORDER BY {order}) TO STDOUT WITH (ENCODING 'UTF8')"))
                lines.append(f"\\copy public.{table} ({cols}) FROM '{data}' WITH (ENCODING 'UTF8')")
                if child := restore_after.get(table):
                    lines += restore_lines(src, child, Path(tmp))
                expected_digest = src.scalar(digest_sql(table, cols, where))
                checks.append(f"DO $check$ BEGIN IF ({digest_sql(table, cols, None)}) IS DISTINCT FROM "
                              f"'{expected_digest}' THEN RAISE EXCEPTION 'nội dung bảng {table} lệch nguồn'; "
                              f"END IF; END $check$;")
            # Content first: setval is not undone by ROLLBACK, so nothing touches a sequence until every
            # table is proven identical to the source.
            lines += checks
            for name, (last, called) in values.items():
                lines.append(f"SELECT setval('public.{name}', {last}, {'true' if called == 't' else 'false'});")
            lines.append("COMMIT;")
            script = Path(tmp) / "load.sql"
            script.write_text("\n".join(lines) + "\n")
            dst.run(script=str(script))

        print("\nđã chép. kiểm lại:")
        bad = 0
        for table, _, _ in PLAN:
            got = int(dst.scalar(f"SELECT count(*) FROM public.{table}"))
            bad += got != expected[table]
            print(f"  {table:22} {got:6} {'✅' if got == expected[table] else f'❌ mong đợi {expected[table]}'}")
        for name, (last, called) in values.items():
            got = dst.rows(f"SELECT last_value, is_called FROM public.{name}")[0]
            bad += got != [last, called]
            if got != [last, called]:
                print(f"  ❌ sequence {name}: {got} ≠ {[last, called]}")
        print(f"  sequence: {len(values)} cái {'khớp' if not bad else 'có lệch'}")
        print(f"  nội dung: {len(PLAN)} bảng trùng md5 với nguồn (đã kiểm TRƯỚC commit)")
        return 1 if bad else 0
    except Refused as error:
        print(f"DỪNG: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
