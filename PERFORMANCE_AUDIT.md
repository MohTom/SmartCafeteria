# PERFORMANCE_AUDIT.md — Central Progress Tracker

Started: 2026-12-24
Source task: `Comprehensive Performance Optimization and Scalability Audit.md`
Solution: `SmartCafeteria.sln` (.NET 10, WPF/MVVM, Dapper + Microsoft.Data.Sqlite, QuestPDF)

## 1. Application Architecture
- `src/SmartCafeteria.Core` — models, enums, interfaces, configuration stores, password policy.
- `src/SmartCafeteria.Data` — `DbContext`, `DatabaseInitializer`, 9 repositories (Dapper + Microsoft.Data.Sqlite; **no EF Core**), validation, seed.
- `src/SmartCafeteria.Services` — analytics/report/PDF/order/menu services.
- `src/SmartCafeteria.Printing` — thermal printing.
- `src/SmartCafeteria.Licensing` — activation.
- `src/SmartCafeteria` — WPF views, view models, themes, App.xaml.cs.
- Tests: `Core.Tests`, `Data.Tests`, `Services.Tests`, `ViewModels.Tests`, `Licensing.Tests`, `UI.Tests` (FlaUI — excluded from normal CI).

## 2. Database Architecture
- 15 tables, `Microsoft.Data.Sqlite`, Dapper, `SMART_CAFETERIA_DB_PATH` override supported in `DbContext.cs`.
- `DbContext.GetConnectionAsync()` sets `PRAGMA foreign_keys = ON` on every open; no WAL/busy_timeout/synchronous/cache_size.
- `DatabaseInitializer.InitializeAsync()` has **zero indexes** beyond primary keys/unique username.
- Schema guards: `SchemaFreezeTests` (15 tables, AppSettings columns), `AnalyticsSchemaFreezeTests` (read-only). Additive `CREATE INDEX IF NOT EXISTS` is compatible.

## 3. Baseline (before any optimization)
Workaround SDK: `%LOCALAPPDATA\Microsoft\dotnet-sdk\dotnet.exe` (machine SDK Roslyn corrupt).
`dotnet test SmartCafeteria.sln --settings SmartCafeteria.runsettings -m:1` (UI.Tests excluded by filter):
- Core.Tests: 54/54 pass
- Services.Tests: 260/260 pass
- ViewModels.Tests: 27/27 pass
- Licensing.Tests: 26/26 pass
- Data.Tests: 96/96 pass on isolated rerun; one parallel-run flake in `ReceiptNumberingTests.ReceiptCounter_IsSeededFromExistingOrders_WhenMissing` (`ObjectDisposedException: SQLitePCL.sqlite3` from `SqliteConnection.ClearAllPools()` concurrent with another test class). Recorded as pre-existing test-isolation issue, not a product defect.
- UI.Tests (FlaUI): not run — launches real exe against `%LOCALAPPDATA%\SmartCafeteria\smart_cafeteria.db`; requires explicit approval + live-data backup/restore.

## 4. Confirmed Bottlenecks (evidence)
| ID | Severity | Location | Root cause |
|---|---|---|---|
| DB-1 | HIGH | `DatabaseInitializer.cs` (15 tables) | Zero non-PK indexes; barcode/category/timestamp/status/OrderId/ProductId lookups do full table scans |
| DB-2 | HIGH | `DbContext.cs:67-72` | No WAL, busy_timeout, synchronous, cache_size PRAGMAs; connection per operation |
| DB-3 | HIGH | `OrderRepository.cs:270-283` `GetOrdersByDateRangeAsync` | N+1: one `OrderItems` query per order |
| DB-4 | HIGH | `SupplierRepository.cs:70-96` | N+1: one `PurchaseOrderItems` query per PO in two methods |
| DB-5 | HIGH | `OrderRepository.cs:102-115` `CreateOrderAsync` | `InventoryTrackingEnabled` calls `ticketConfigStore.Load()` (disk I/O) per cart item; per-item INSERT/UPDATE |
| DB-6 | HIGH | `OrderRepository.cs:252-268` `GetDashboardStatsAsync` | Loads entire `Orders` and `Products` tables into memory for 4 aggregates |
| DB-7 | MEDIUM | `ProductRepository.cs:59-69` `GetProductsByCategoryAsync("all")` | Leaks first `SqliteConnection` before delegating to `GetAllProductsAsync()` |
| DB-8 | MEDIUM | `OrderRepository.cs:132-148`, `ProductRepository.cs:18-24`, `LogRepository.cs:19`, `AccountRepository.cs:24` | Unbounded full-table loads; no DB-side paging/filtering |
| DB-9 | MEDIUM | `AnalyticsService.cs:47-61` | Loads all orders, products, logs, suppliers, POs, employees into memory; date filtered in C# |
| UI-1 | HIGH | `MenuView.xaml:65`, `InventoryView.xaml:30`, `OrdersView.xaml:31`, `ReportsAnalyticsView.xaml:78` and 7+ others | External `ScrollViewer` + non-virtualizing `ItemsControl`/`WrapPanel`; zero `IsVirtualizing` anywhere; per-item `DropShadowEffect` |
| UI-2 | HIGH | `MenuViewModel.cs:89,99-118`, `InventoryViewModel.cs:65,67-80` | Per-keystroke full collection rebuild with no debounce/CTS |
| UI-3 | HIGH | `MenuViewModel.cs:134`, `186` | `Cart.FirstOrDefault` linear scan on hot POS add path |
| UI-4 | HIGH | `App.xaml.cs:232` | `Task.Run(...).GetAwaiter().GetResult()` blocking shutdown with no timeout |
| UI-5 | MEDIUM | `OrdersViewModel.cs:67-70`, `AccountingViewModel.cs:74`, `ReportsViewModel.cs:116-128` | Full DB reload / collection rebuild per filter change; fire-and-forget without CTS |
| UI-6 | MEDIUM | `SettingsViewModel.cs:322-349,388-415,107` | Synchronous JSON/printer I/O per slider tick on UI thread; `_remoteAccess.StatusChanged` handler never unsubscribed |
| MEM-1 | LOW | `MainViewModel.cs:204-234` | `CancellationTokenSource` per notification never disposed |
| MEM-2 | LOW | `MainWindow.xaml.cs:31-33,24` | `DependencyPropertyDescriptor.AddValueChanged` and timer tick never removed |

## 5. Optimization Plan & Progress
Legend: [ ] pending · [~] in progress · [x] verified complete

### Phase 1 — Baseline & tooling
- [x] Inspect solution, identify DB tech and bottlenecks
- [x] Baseline automated test run (463 non-UI tests)
- [x] Isolated dataset generator (`tests/SmartCafeteria.Perf.Tests/PerfDataset.cs`)
- [x] Query-count instrumentation + benchmark harness (`PERFORMANCE_BENCHMARKS.md`)

### Phase 2 — Database & SQL
- [x] DB-1: versioned idempotent index migration (17 indexes) + `EXPLAIN QUERY PLAN` verification
- [x] DB-2: WAL/busy_timeout/cache_size/temp_store PRAGMAs; synchronous=FULL preserved
- [x] DB-3/DB-4: batch `WHERE ... IN @Ids` + `GroupBy` to remove N+1
- [x] DB-5: hoist config read out of loop; batched multi-row item INSERT + CTE inventory UPDATE
- [x] DB-6: SQL aggregate dashboard stats + `IOrderAggregateReader` summary
- [x] DB-7: fix connection leak; add indexed `GetProductByBarcodeAsync`
- [x] DB-8: incremental paging in product views; SQL date-range/aggregate paths for orders and accounting
- [~] DB-9: analytics still takes a single consistent snapshot; date-filtered order path is now 2 queries + indexed; full SQL rewrite deferred to preserve report parity/schema freeze

### Phase 3 — WPF UI
- [x] UI-1: virtualization on bounded linear lists + incremental paging on WrapPanel grids (preserve visuals/RTL/AutomationIds)
- [x] UI-2: 250 ms debounce in Menu/Inventory search; barcode exact lookup available in repository
- [x] UI-3: dictionary lookup for cart hot path
- [x] UI-4: bounded 2-second remote-access shutdown wait
- [x] UI-5/UI-6: cached order filtering, 200 ms slider-save debounce, unsubscribed status handler

### Phase 4 — MVVM & Memory
- [x] MEM-1/MEM-2: dispose CTS, remove value-changed hooks and timer tick on close

### Phase 5 — Caching
- [x] Evaluated and intentionally deferred (tiny reference tables already in SQLite page cache; see `PERFORMANCE_BENCHMARKS.md` §6)

### Phase 6 — Tests & gates
- [x] Query-count budgets, `EXPLAIN QUERY PLAN` assertions, throughput assertions in `SmartCafeteria.Perf.Tests`
- [x] Migration/index parity via existing `SchemaFreezeTests` + full Data/Services/ViewModels/Licensing/Core suites

### Phase 7 — Verification & final report
- [x] Before/after benchmarks on isolated datasets (`PERFORMANCE_BENCHMARKS.md`)
- [x] Full regression: `scripts\test-dotnet.ps1` green — Core 54, Services 260, Data 96, UI 80/80, ViewModels 27, Licensing 26, Perf 3, RemoteAccess 22, Cloud 48
- [x] Final production-readiness report after launch gates (§7)

## 7. Final Production-Readiness Report (2026-12-27)
- **Verdict: CONDITIONAL GO for controlled/internal release; NO-GO for public distribution** until the external blockers below are cleared.
- **Verified HEAD:** `600586ed3839f2f698cd5f47c80c553bc22934a0`; CI run `52133023373` all 4 jobs green (Desktop and platform (.NET), Mobile (Expo), Integration (PostgreSQL live API), Maestro Android E2E); `maestro-results/report.xml` 3/3 PASS (`148.0s`).
- **Prior CI flake resolved:** run `52124457689` (`cff19aa`) attempt 1 failed Maestro at step 16 on `id: login.email is visible` for all 3 flows; attempt 2 on the same commit passed 3/3, confirming transient emulator cold-start flake. `600586e` removed the UTF-8 BOM from `.github/scripts/run-maestro-android.sh`, restored failure diagnostics (UI dump, screenshot, logcat, API log), and added one automatic retry.
- **Performance outcome:** `Data.Tests` `4m52s -> 2m07s` (-56%), `Services.Tests` `47s -> 21s` (-55%); 17 additive idempotent indexes, WAL + PRAGMAs (`synchronous=FULL` preserved), N+1 elimination, SQL aggregates, connection-leak fix, virtualization/bounded paging, search debounce, O(1) cart, bounded shutdown; zero schema drift, zero new NuGet packages, zero business-rule/RTL/printing changes, 0 warnings.
- **Deferred by design:** DB-9 `AnalyticsService` single consistent snapshot (2 indexed order queries + indexed path; full SQL rewrite deferred to preserve report parity/schema freeze); reference-table caching (tiny tables already in SQLite page cache).
- **Local desktop gate:** build `0 warning(s), 0 error(s)`; `scripts\test-dotnet.ps1` full serialized gate `616/616 PASS` including `SmartCafeteria.UI.Tests` `80/80`. Residual local-only FlaUI UIA tree-pruning flakes (4/80 on one rerun) are excluded from CI; root cause documented in `PROGRESS.md` 2026-12-27 addendum.
- **Live data integrity:** `%LOCALAPPDATA%\SmartCafeteria\smart_cafeteria.db` SHA256 `7DCA1AA94A5B21D40D24EF2A24C6F1A201C45A348C24607034AF7F0EADD2CF76` (184,320 bytes), `printer.json` SHA256 `0674F64339A3405556B23AC8BE8324A118DF7CAA53844E4E226B4BA8D7CB0B22` (93 bytes), unchanged before/after all local verification; `0` `SmartCafeteria.exe` processes remaining.
- **Security/review closure:** CRITICAL/HIGH items from `reviewReport.md` addressed with evidence in `artifacts\release-evidence\2026-12-26\execution-log.md` (generated first-run admin password + `MustChangePassword`, repository/admin guards, PBKDF2 v2 `600_000` + lockout/audit, public-column user projection, atomic `OrderCounters`, Win32 checks/free, PDF off-UI-thread, zero `catch {}` in `src`, LIKE escaping, single `LicenseType.Community`). `reviewReport.md` remains a historical BLOCK record.
- **External blockers:** CA-issued OV/EV code-signing certificate (self-signed thumbprint `A9FC9D49203637ED8492468475EA989F84C6575C` cannot establish public trust/SmartScreen); clean Windows VM Part 10 per-machine MSI install; SMTP/APNs/FCM credentialed notification E2E; production cloud host/DB/secrets/CORS/TLS/backup/monitoring; iOS push/device/macOS signing; local physical Android/emulator smoke; version bump from `1.0.0` before public release; npm audit residual transitive dev-tooling advisories accepted (no non-breaking fix).

## 6. Safety Rules
- All work uses `SMART_CAFETERIA_DB_PATH` isolated databases; never touch `%LOCALAPPDATA%\SmartCafeteria\smart_cafeteria.db`.
- Additive schema changes only (`CREATE INDEX IF NOT EXISTS`); no new tables/columns (schema freeze).
- No business-rule, RTL, invoice, printing, or financial-calculation changes.
- No new NuGet dependencies.
- Never delete/weaken/disable existing tests.
