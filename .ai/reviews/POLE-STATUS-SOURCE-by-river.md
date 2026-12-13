# POLE-STATUS-SOURCE — River review

Reviewed `e883395` against `2930c67` on 13/12/2026 using River / DeepSeek-V4.1-Flash-1017 in read-only mode.

## Standards

- **Medium · Map obtained WorkOrders transitively via Survey.** Added an explicit ProjectReference. Map already composes read models across modules. A single projection returns the repair ID through the WorkOrder commune and assignee filter, as verified by the same-commune engineer test.
- **Low · The new enum was missing from the storage/wire parity test.** Added `PoleStatusSourceChannel` to the existing parity theory and asserted the literal stored value `repair`.

The short River pass also raised contract and nullability questions. PSS-1…4 are recorded in the contract drift layer. Both generated OpenAPI files and WP5's TypeScript output include the new fields with nullability. The migration test confirms the enum CHECK and EF model agree.

## Spec

River's full Spec pass reported **no actionable findings**.
