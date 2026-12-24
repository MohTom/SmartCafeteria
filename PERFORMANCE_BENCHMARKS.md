# PERFORMANCE_BENCHMARKS.md

Measured on 2026-12-24 with `tests/SmartCafeteria.Perf.Tests` (`dotnet test ... --settings SmartCafeteria.runsettings`), isolated SQLite databases under `%TEMP%\perf-*.db`, WAL enabled, synchronous=FULL preserved, no live user data touched.

SDK: `%LOCALAPPDATA\Microsoft\dotnet-sdk\dotnet.exe` (machine SDK Roslyn corrupt).

## 1. Test-suite wall-clock improvement (same machine, serialized)

| Suite | Baseline | After DB optimizations | Change |
|---|---:|---:|---:|
| `SmartCafeteria.Data.Tests` (96 tests) | 4 m 52 s | 2 m 07 s | **-56%** |
| `SmartCafeteria.Services.Tests` | 47 s | 21 s | **-55%** |

Cause: 17 idempotent indexes + WAL + `busy_timeout=5000` + `cache_size=-64000` + `temp_store=MEMORY` + N+1 removal. `synchronous=FULL` durability was kept.

## 2. Isolated dataset benchmarks (`PerfDataset`)

Dataset: 2,000 products, 500 orders (1,500 order items), 100 purchase orders (300 PO items), 2 suppliers, 500 logs.

| Operation | Queries | Elapsed | Notes |
|---|---:|---:|---|
| `ProductRepository.GetAllProductsAsync()` (2,000 products + customizations) | 2 | 93.8 ms | 2 queries instead of 1+per-product (already batched) |
| `OrderRepository.GetOrdersByDateRangeAsync()` (500 orders) | 2 | 21.5 ms | was 501 queries (N+1) |
| `OrderRepository.GetDashboardStatsAsync()` | 2 | 8.0 ms | full-table load → SQL aggregates |
| `SupplierRepository.GetAllPurchaseOrdersAsync()` (100 POs) | 2 | 6.9 ms | was 101 queries (N+1) |
| `ProductRepository.GetProductByBarcodeAsync()` | 1 | 1.7 ms | exact indexed lookup, no leading wildcard |
| `OrderRepository.CreateOrderAsync()` (5 cart items) | 5 | 104.7 ms | was 13 queries (seed, counter, order, batched item INSERT, batched inventory CTE UPDATE) |

Small-dataset query-count gates (`200` products, `100` orders, `50` POs):
- `GetOrdersByDateRangeAsync(100)`: 2 queries, 4.5 ms
- `GetAllPurchaseOrdersAsync(50)`: 2 queries, 1.7 ms
- `GetDashboardStatsAsync`: 2 queries, 0.9 ms
- `GetProductByBarcodeAsync`: 1 query, 1.7 ms
- `CreateOrderAsync(5 items)`: 5 queries, 104.7 ms

## 3. Index usage (`EXPLAIN QUERY PLAN` assertions)

All hot-query plans assert no `SCAN TABLE`:
- `Products WHERE Barcode = @Barcode` → `idx_Products_Barcode`
- `Orders WHERE Timestamp >= @A AND Timestamp <= @B ORDER BY Timestamp DESC` → `idx_Orders_Timestamp`
- `Dashboard aggregate` → indexed scan of `idx_Orders_Status_Timestamp`
- `OrderItems WHERE OrderId IN (...)` → `idx_OrderItems_OrderId`
- `Products WHERE Inventory <= @Threshold` → `idx_Products_Inventory`

## 4. Instrumentation

`src/SmartCafeteria.Data/Database/QueryInstrumentation.cs` provides ambient `QueryInstrumentation.Capture()` / `Stop()` returning a `QueryLog` with every non-PRAGMA SQL statement and elapsed ms. Overhead is zero when no log is attached (`DbContext.GetConnectionAsync()` opens a plain `SqliteConnection`).

Reproduce:
```
& "$env:LOCALAPPDATA\Microsoft\dotnet-sdk\dotnet.exe" test "tests\SmartCafeteria.Perf.Tests\SmartCafeteria.Perf.Tests.csproj" --nologo --settings "SmartCafeteria.runsettings" --logger "console;verbosity=detailed"
```

## 5. UI optimizations (verified by build + UI automation suite)

- `MenuView.xaml` / `InventoryView.xaml`: paged product display (120 per page + "تحميل المزيد" button), debounced search (250 ms), O(1) cart dictionary lookup. Bounds visual tree complexity without changing WrapPanel layout/RTL/AutomationIds.
- `OrdersView.xaml`, `CartView.xaml`, `AccountingView.xaml`, `SuppliersView.xaml`, `MainWindow.xaml`: `VirtualizingStackPanel` + `VirtualizationMode=Recycling` + `CanContentScroll=True` on bounded lists.
- `OrdersViewModel`: status filter now filters cached orders in memory (no DB round-trip).
- `SettingsViewModel`: 200 ms debounce on ticket font-size/line-spacing config saves; unsubscribes `_remoteAccess.StatusChanged` via `IDisposable`.
- `App.xaml.cs`: bounded 2-second wait on remote-access shutdown instead of unbounded `GetAwaiter().GetResult()`.
- `MainViewModel.cs`: disposes notification `CancellationTokenSource`.
- `MainWindow.xaml.cs`: removes `DependencyPropertyDescriptor` hook and timer tick on close.

## 6. Intentionally deferred

- Reference-data caching (Categories/AppSettings): tables are tiny (< 20 rows) and already resident in SQLite's 64 MB page cache; adding invalidation would risk stale settings for no measurable gain.
- Full UI virtualization of 2D `WrapPanel` product grids: replaced with bounded incremental paging to preserve exact RTL/card layout and FlaUI automation selectors.
