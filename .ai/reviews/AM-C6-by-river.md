# AM-C6 — River review, 11/12/2026

River (`deepseek-ai/DeepSeek-V4.1-Flash-1017`) independently reviewed `451b1c9...70c9fcf` in two read-only sessions. Both reviewed the implementation by inspection and used the recorded PostGIS results as execution evidence.

## Standards

River found a P2 in `AssetMaintenanceTests`. The inventory test searched only the first 200 rows. An older inventory of at least 200 assets could put the test subject on page two and fail an otherwise correct API. The relevant rule is [Danh sách phân trang trong test](../../docs/agents/traps/testing.md#danh-sách-phân-trang-trong-test-không-đảm-bảo-chứa-tài-sản-vừa-tạo-18112026).

The test now searches by ID until it finds the asset or reaches the reported total. The Power Cabinet and IoT Node cases both failed on PostGIS with 200 older assets of each kind planted temporarily, then both passed with the fix. After removing the temporary fixtures, the focused suite passed all 136 tests again.

River approved the follow-up test patch in session `01a2646e-f327-7b11-bc8b-547704c5e0d4`. No blocking findings remain.

## Spec

River approved the shared date calculation for the three web groups and the two Android flows. It confirmed the precedence of actual history over installation, the null last-visit timestamp before the first visit, and the unknown state when the base date or interval is missing. The OpenAPI diff only changes the status filter description. The follow-up changed only test code.
