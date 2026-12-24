using Dapper;
using Microsoft.Data.Sqlite;
using SmartCafeteria.Data.Database;

namespace SmartCafeteria.Perf.Tests;

internal sealed class PerfDataset : IDisposable
{
    public string DbPath { get; }
    public DbContext Context { get; }
    public int ProductCount { get; }
    public int OrderCount { get; }
    public int PurchaseOrderCount { get; }

    public PerfDataset(int products = 2000, int orders = 500, int purchaseOrders = 100)
    {
        ProductCount = products;
        OrderCount = orders;
        PurchaseOrderCount = purchaseOrders;
        DbPath = Path.Combine(Path.GetTempPath(), $"perf-{Guid.NewGuid():N}.db");
        Context = new DbContext(DbPath);
    }

    public async Task CreateAsync()
    {
        await new DatabaseInitializer(Context).InitializeAsync();
        await using var conn = new SqliteConnection(Context.ConnectionString);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();

        var now = DateTime.Now;
        var categories = new[] { "drinks", "food", "snacks", "desserts" };
        var products = new List<object>(ProductCount);
        for (int i = 0; i < ProductCount; i++)
        {
            products.Add(new
            {
                Id = $"prod-{i:D6}",
                NameAr = $"منتج {i:D6}",
                NameEn = $"Product {i:D6}",
                Price = 10.0 + (i % 50),
                Category = categories[i % categories.Length],
                Inventory = 1000,
                Barcode = $"BC{i:D8}"
            });
        }
        await conn.ExecuteAsync(
            "INSERT INTO Products (Id, NameAr, NameEn, Price, Category, Inventory, Barcode) VALUES (@Id, @NameAr, @NameEn, @Price, @Category, @Inventory, @Barcode)",
            products, tx);

        var orders = new List<object>(OrderCount);
        var orderItems = new List<object>(OrderCount * 3);
        for (int i = 0; i < OrderCount; i++)
        {
            var id = $"ord-{i:D6}";
            var ts = now.AddMinutes(-i * 7).ToString("yyyy-MM-dd HH:mm:ss.fffffff");
            orders.Add(new
            {
                Id = id,
                Code = (i + 1).ToString(),
                Subtotal = 45.0,
                CustomizationsTotal = 0.0,
                Total = 45.0,
                PaymentMethod = 0,
                Status = 0,
                Timestamp = ts,
                StationId = "PERF",
                CashierName = "perf",
                OrderType = 0,
                Notes = ""
            });
            for (int j = 0; j < 3; j++)
            {
                orderItems.Add(new
                {
                    Id = $"oi-{i:D6}-{j}",
                    OrderId = id,
                    ProductId = $"prod-{(i + j) % ProductCount:D6}",
                    ProductNameAr = "منتج",
                    ProductNameEn = "Product",
                    ProductPrice = 15.0,
                    ProductCategory = categories[j],
                    Quantity = 1,
                    CustomizationsTotal = 0.0,
                    Notes = "",
                    SelectedCustomizationsJson = "[]"
                });
            }
        }
        await conn.ExecuteAsync(
            "INSERT INTO Orders (Id, Code, Subtotal, CustomizationsTotal, Total, PaymentMethod, Status, Timestamp, StationId, CashierName, OrderType, Notes) VALUES (@Id, @Code, @Subtotal, @CustomizationsTotal, @Total, @PaymentMethod, @Status, @Timestamp, @StationId, @CashierName, @OrderType, @Notes)",
            orders, tx);
        await conn.ExecuteAsync(
            "INSERT INTO OrderItems (Id, OrderId, ProductId, ProductNameAr, ProductNameEn, ProductPrice, ProductCategory, Quantity, CustomizationsTotal, Notes, SelectedCustomizationsJson) VALUES (@Id, @OrderId, @ProductId, @ProductNameAr, @ProductNameEn, @ProductPrice, @ProductCategory, @Quantity, @CustomizationsTotal, @Notes, @SelectedCustomizationsJson)",
            orderItems, tx);

        var suppliers = new List<object>
        {
            new { Id = "sup-1", Name = "Supplier 1", CreatedAt = now.ToString("yyyy-MM-dd HH:mm:ss") },
            new { Id = "sup-2", Name = "Supplier 2", CreatedAt = now.ToString("yyyy-MM-dd HH:mm:ss") }
        };
        await conn.ExecuteAsync(
            "INSERT INTO Suppliers (Id, Name, CreatedAt) VALUES (@Id, @Name, @CreatedAt)",
            suppliers, tx);

        var poList = new List<object>(PurchaseOrderCount);
        var poItems = new List<object>(PurchaseOrderCount * 3);
        for (int i = 0; i < PurchaseOrderCount; i++)
        {
            var id = $"po-{i:D6}";
            poList.Add(new
            {
                Id = id,
                Code = $"PO-{i:D6}",
                SupplierId = i % 2 == 0 ? "sup-1" : "sup-2",
                SupplierName = $"Supplier {i % 2 + 1}",
                Date = now.AddDays(-i).ToString("yyyy-MM-dd HH:mm:ss"),
                TotalAmount = 300.0,
                Status = 0,
                Notes = ""
            });
            for (int j = 0; j < 3; j++)
            {
                poItems.Add(new
                {
                    Id = $"poi-{i:D6}-{j}",
                    PurchaseOrderId = id,
                    ProductId = $"prod-{j:D6}",
                    ProductName = "Product",
                    Quantity = 10,
                    UnitCost = 10.0
                });
            }
        }
        await conn.ExecuteAsync(
            "INSERT INTO PurchaseOrders (Id, Code, SupplierId, SupplierName, Date, TotalAmount, Status, Notes) VALUES (@Id, @Code, @SupplierId, @SupplierName, @Date, @TotalAmount, @Status, @Notes)",
            poList, tx);
        await conn.ExecuteAsync(
            "INSERT INTO PurchaseOrderItems (Id, PurchaseOrderId, ProductId, ProductName, Quantity, UnitCost) VALUES (@Id, @PurchaseOrderId, @ProductId, @ProductName, @Quantity, @UnitCost)",
            poItems, tx);

        var logs = new List<object>(500);
        for (int i = 0; i < 500; i++)
        {
            logs.Add(new
            {
                Id = $"log-{i:D6}",
                Timestamp = now.AddMinutes(-i).ToString("yyyy-MM-dd HH:mm:ss"),
                Message = $"Event {i}",
                Level = "info"
            });
        }
        await conn.ExecuteAsync(
            "INSERT INTO SystemLogs (Id, Timestamp, Message, Level) VALUES (@Id, @Timestamp, @Message, @Level)",
            logs, tx);

        tx.Commit();
    }

    public void Dispose()
    {
        QueryInstrumentation.Stop();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var p = DbPath + suffix;
            if (File.Exists(p))
            {
                try { File.Delete(p); } catch (IOException) { }
            }
        }
    }
}
