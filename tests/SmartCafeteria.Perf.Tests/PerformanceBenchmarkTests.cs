using Dapper;
using SmartCafeteria.Core.Enums;
using SmartCafeteria.Core.Models;
using SmartCafeteria.Data.Database;
using SmartCafeteria.Data.Repositories;
using Xunit;
using Xunit.Abstractions;

namespace SmartCafeteria.Perf.Tests;

[Trait("Category", "Benchmark")]
public sealed class PerformanceBenchmarkTests(ITestOutputHelper output)
{
    private static async Task<(QueryLog Log, double Ms)> MeasureAsync(Func<Task> action)
    {
        var log = QueryInstrumentation.Capture();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try { await action(); }
        finally { sw.Stop(); QueryInstrumentation.Stop(); }
        return (log, sw.Elapsed.TotalMilliseconds);
    }

    [Fact]
    public async Task QueryCountGates_NoNPlusOne()
    {
        using var data = new PerfDataset(products: 200, orders: 100, purchaseOrders: 50);
        await data.CreateAsync();

        var ordersRepo = new OrderRepository(data.Context, null!, new PerfTicketConfigStore());
        var suppliersRepo = new SupplierRepository(data.Context, new PerfCurrentUser());
        var productsRepo = new ProductRepository(data.Context);

        var range = await MeasureAsync(async () =>
            await ordersRepo.GetOrdersByDateRangeAsync(DateTime.Now.AddDays(-400), DateTime.Now.AddDays(1)));
        output.WriteLine($"GetOrdersByDateRangeAsync(100): {range.Ms:F1} ms, {range.Log.Count} queries");
        Assert.InRange(range.Log.Count, 1, 2);

        var po = await MeasureAsync(async () => await suppliersRepo.GetAllPurchaseOrdersAsync());
        output.WriteLine($"GetAllPurchaseOrdersAsync(50): {po.Ms:F1} ms, {po.Log.Count} queries");
        Assert.InRange(po.Log.Count, 1, 2);

        var dashboard = await MeasureAsync(async () => await ordersRepo.GetDashboardStatsAsync(5));
        output.WriteLine($"GetDashboardStatsAsync: {dashboard.Ms:F1} ms, {dashboard.Log.Count} queries");
        Assert.InRange(dashboard.Log.Count, 1, 2);

        var barcode = await MeasureAsync(async () => await productsRepo.GetProductByBarcodeAsync("BC000123"));
        output.WriteLine($"GetProductByBarcodeAsync: {barcode.Ms:F1} ms, {barcode.Log.Count} queries");
        Assert.InRange(barcode.Log.Count, 1, 2);

        var cart = new List<CartItem>
        {
            new() { Product = new Product { Id = "prod-000000", NameAr = "أ", NameEn = "A", Price = 10 }, Quantity = 1 },
            new() { Product = new Product { Id = "prod-000001", NameAr = "ب", NameEn = "B", Price = 10 }, Quantity = 1 },
            new() { Product = new Product { Id = "prod-000002", NameAr = "ج", NameEn = "C", Price = 10 }, Quantity = 1 },
            new() { Product = new Product { Id = "prod-000003", NameAr = "د", NameEn = "D", Price = 10 }, Quantity = 1 },
            new() { Product = new Product { Id = "prod-000004", NameAr = "هـ", NameEn = "E", Price = 10 }, Quantity = 1 }
        };
        var create = await MeasureAsync(async () => await ordersRepo.CreateOrderAsync(
            cart, PaymentMethod.Cash, "PERF", "perf", false, null));
        output.WriteLine($"CreateOrderAsync(5 items): {create.Ms:F1} ms, {create.Log.Count} queries");
        Assert.True(create.Log.Count <= 5, $"Expected <=5 queries, got {create.Log.Count}");
    }

    [Fact]
    public async Task Indexes_UsedOnHotQueries()
    {
        using var data = new PerfDataset(products: 2000, orders: 500, purchaseOrders: 100);
        await data.CreateAsync();

        await using var conn = new Microsoft.Data.Sqlite.SqliteConnection(data.Context.ConnectionString);
        await conn.OpenAsync();
        var cases = new (string Label, string Query)[]
        {
            ("Products barcode", "EXPLAIN QUERY PLAN SELECT * FROM Products WHERE Barcode = 'BC000123'"),
            ("Orders date range", "EXPLAIN QUERY PLAN SELECT * FROM Orders WHERE Timestamp >= @A AND Timestamp <= @B ORDER BY Timestamp DESC"),
            ("Dashboard aggregate", "EXPLAIN QUERY PLAN SELECT Status, SUM(Total), COUNT(*) FROM Orders GROUP BY Status"),
            ("OrderItems batch", "EXPLAIN QUERY PLAN SELECT * FROM OrderItems WHERE OrderId IN ('a','b','c')"),
            ("Low stock", "EXPLAIN QUERY PLAN SELECT * FROM Products WHERE Inventory <= 5")
        };
        foreach (var (label, query) in cases)
        {
            var plan = await conn.QueryAsync<string>(query, new { A = "2020-01-01", B = "2030-01-01" });
            var text = string.Join(" | ", plan);
            output.WriteLine($"{label}: {text}");
            Assert.DoesNotContain("SCAN TABLE", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task LargeDataset_Throughput()
    {
        using var data = new PerfDataset(products: 2000, orders: 500, purchaseOrders: 100);
        await data.CreateAsync();

        var ordersRepo = new OrderRepository(data.Context, null!, new PerfTicketConfigStore());
        var productsRepo = new ProductRepository(data.Context);
        var suppliersRepo = new SupplierRepository(data.Context, new PerfCurrentUser());

        var allProducts = await MeasureAsync(async () => await productsRepo.GetAllProductsAsync());
        var dateRange = await MeasureAsync(async () => await ordersRepo.GetOrdersByDateRangeAsync(DateTime.Now.AddYears(-1), DateTime.Now.AddDays(1)));
        var dashboard = await MeasureAsync(async () => await ordersRepo.GetDashboardStatsAsync(5));
        var po = await MeasureAsync(async () => await suppliersRepo.GetAllPurchaseOrdersAsync());

        output.WriteLine($"2000 products: {allProducts.Ms:F1} ms ({allProducts.Log.Count} queries)");
        output.WriteLine($"500 orders range: {dateRange.Ms:F1} ms ({dateRange.Log.Count} queries)");
        output.WriteLine($"dashboard: {dashboard.Ms:F1} ms ({dashboard.Log.Count} queries)");
        output.WriteLine($"100 POs with items: {po.Ms:F1} ms ({po.Log.Count} queries)");

        Assert.True(allProducts.Ms < 3000, $"GetAllProducts too slow: {allProducts.Ms:F1} ms");
        Assert.True(dateRange.Ms < 1000, $"GetOrdersByDateRange too slow: {dateRange.Ms:F1} ms");
        Assert.True(dashboard.Ms < 100, $"GetDashboardStats too slow: {dashboard.Ms:F1} ms");
        Assert.True(po.Ms < 1000, $"GetAllPurchaseOrders too slow: {po.Ms:F1} ms");
    }
}
