using Dapper;
using SmartCafeteria.Core.Configuration;
using SmartCafeteria.Core.Models;
using SmartCafeteria.Core.Enums;
using SmartCafeteria.Core.Interfaces;
using SmartCafeteria.Data.Database;

namespace SmartCafeteria.Data.Repositories;

public interface IOrderAggregateReader
{
    Task<(decimal TotalRevenue, int OrderCount)> GetOrderSummaryAsync(DateTime start, DateTime end);
}

public class OrderRepository : IOrderService, IOrderAggregateReader
{
    private readonly DbContext _dbContext;
    private readonly IProductService _productService;
    private readonly ITicketConfigStore? _ticketConfigStore;

    public OrderRepository(DbContext dbContext, IProductService productService, ITicketConfigStore? ticketConfigStore = null)
    {
        _dbContext = dbContext;
        _productService = productService;
        _ticketConfigStore = ticketConfigStore;
    }

    private bool InventoryTrackingEnabled =>
        _ticketConfigStore?.Load().EnforceInventoryTracking ?? true;

    public async Task<Order> CreateOrderAsync(List<CartItem> items, PaymentMethod paymentMethod, string stationId, string cashierName, bool isPreOrder, string? pickupTime, OrderType orderType = OrderType.Local, string notes = "")
    {
        using var conn = await _dbContext.GetConnectionAsync();
        using var transaction = conn.BeginTransaction();

        try
        {
            var orderId = $"ord-{Guid.NewGuid():N}";
            // Daily receipt number allocated atomically inside the same
            // transaction as the order. If today has no counter row yet it is
            // seeded from the existing orders of today (upgrade path), then the
            // atomic upsert increments it. Deleting an order never reuses a
            // number because the counter never goes down.
            var now = DateTime.Now;
            var counterDate = now.ToString("yyyy-MM-dd");
            await conn.ExecuteAsync(
                @"INSERT INTO OrderCounters (Date, LastNumber)
                  SELECT @Date, COUNT(*) FROM Orders WHERE Timestamp >= @DayStart AND Timestamp < @NextDayStart
                  ON CONFLICT(Date) DO NOTHING",
                new { Date = counterDate, DayStart = counterDate, NextDayStart = now.AddDays(1).ToString("yyyy-MM-dd") }, transaction);
            var nextNumber = await conn.ExecuteScalarAsync<int>(
                @"INSERT INTO OrderCounters (Date, LastNumber) VALUES (@Date, 1)
                  ON CONFLICT(Date) DO UPDATE SET LastNumber = LastNumber + 1
                  RETURNING LastNumber",
                new { Date = counterDate }, transaction);
            var code = nextNumber.ToString();

            decimal subtotal = 0;
            decimal customizationsTotal = 0;

            var orderItems = new List<OrderItem>();
            foreach (var item in items)
            {
                var itemCustomizationsTotal = item.SelectedCustomizations.Sum(c => c.Price) * item.Quantity;
                subtotal += item.Product.Price * item.Quantity;
                customizationsTotal += itemCustomizationsTotal;

                var orderItem = new OrderItem
                {
                    Id = $"oi-{Guid.NewGuid():N}",
                    OrderId = orderId,
                    ProductId = item.Product.Id,
                    ProductNameAr = item.Product.NameAr,
                    ProductNameEn = item.Product.NameEn,
                    ProductPrice = item.Product.Price,
                    ProductCategory = item.Product.Category,
                    Quantity = item.Quantity,
                    CustomizationsTotal = itemCustomizationsTotal,
                    Notes = item.Notes,
                    SelectedCustomizationsJson = System.Text.Json.JsonSerializer.Serialize(item.SelectedCustomizations)
                };
                orderItems.Add(orderItem);
            }

            var order = new Order
            {
                Id = orderId,
                Code = code,
                Subtotal = subtotal,
                CustomizationsTotal = customizationsTotal,
                Total = subtotal + customizationsTotal,
                PaymentMethod = paymentMethod,
                PaymentStatus = "paid",
                Status = OrderStatus.Received,
                Timestamp = now,
                StationId = stationId,
                CashierName = cashierName,
                IsPreOrder = isPreOrder,
                PickupTime = pickupTime,
                OrderType = orderType,
                Notes = notes ?? string.Empty,
                Items = orderItems
            };

            await conn.ExecuteAsync(
                "INSERT INTO Orders (Id, Code, Subtotal, CustomizationsTotal, Total, PaymentMethod, PaymentStatus, Status, Timestamp, StationId, CashierName, IsPreOrder, PickupTime, OrderType, Notes) VALUES (@Id, @Code, @Subtotal, @CustomizationsTotal, @Total, @PaymentMethod, @PaymentStatus, @Status, @Timestamp, @StationId, @CashierName, @IsPreOrder, @PickupTime, @OrderType, @Notes)",
                order, transaction);

            if (orderItems.Count > 0)
            {
                for (int offset = 0; offset < orderItems.Count; offset += 200)
                {
                    var batch = orderItems.Skip(offset).Take(200).ToList();
                    var rowValues = new List<string>(batch.Count);
                    var itemParams = new DynamicParameters();
                    for (int i = 0; i < batch.Count; i++)
                    {
                        var item = batch[i];
                        rowValues.Add(@$"(@Id{i}, @OrderId{i}, @ProductId{i}, @ProductNameAr{i}, @ProductNameEn{i}, @ProductPrice{i}, @ProductCategory{i}, @Quantity{i}, @CustomizationsTotal{i}, @Notes{i}, @SelectedCustomizationsJson{i})");
                        itemParams.Add($"Id{i}", item.Id);
                        itemParams.Add($"OrderId{i}", item.OrderId);
                        itemParams.Add($"ProductId{i}", item.ProductId);
                        itemParams.Add($"ProductNameAr{i}", item.ProductNameAr);
                        itemParams.Add($"ProductNameEn{i}", item.ProductNameEn);
                        itemParams.Add($"ProductPrice{i}", item.ProductPrice);
                        itemParams.Add($"ProductCategory{i}", item.ProductCategory);
                        itemParams.Add($"Quantity{i}", item.Quantity);
                        itemParams.Add($"CustomizationsTotal{i}", item.CustomizationsTotal);
                        itemParams.Add($"Notes{i}", item.Notes);
                        itemParams.Add($"SelectedCustomizationsJson{i}", item.SelectedCustomizationsJson);
                    }
                    await conn.ExecuteAsync(
                        "INSERT INTO OrderItems (Id, OrderId, ProductId, ProductNameAr, ProductNameEn, ProductPrice, ProductCategory, Quantity, CustomizationsTotal, Notes, SelectedCustomizationsJson) VALUES " +
                        string.Join(", ", rowValues), itemParams, transaction);
                }
            }

            if (InventoryTrackingEnabled && orderItems.Count > 0)
            {
                var required = orderItems
                    .GroupBy(i => i.ProductId)
                    .Select(g => (ProductId: g.Key, Quantity: g.Sum(i => i.Quantity)))
                    .ToList();
                for (int offset = 0; offset < required.Count; offset += 500)
                {
                    var batch = required.Skip(offset).Take(500).ToList();
                    var inventoryParams = new DynamicParameters();
                    var requiredRows = new List<string>(batch.Count);
                    for (int i = 0; i < batch.Count; i++)
                    {
                        requiredRows.Add(@$"(@P{i}, @Q{i})");
                        inventoryParams.Add($"P{i}", batch[i].ProductId);
                        inventoryParams.Add($"Q{i}", batch[i].Quantity);
                    }
                    var affected = await conn.ExecuteAsync(
                        "WITH Required(ProductId, Qty) AS (VALUES " + string.Join(", ", requiredRows) + @")
                         UPDATE Products SET Inventory = Inventory - (SELECT Qty FROM Required WHERE Required.ProductId = Products.Id)
                         WHERE Id IN (SELECT ProductId FROM Required)
                           AND Inventory >= (SELECT Qty FROM Required WHERE Required.ProductId = Products.Id)",
                        inventoryParams, transaction);
                    if (affected != batch.Count)
                    {
                        var available = (await conn.QueryAsync<(string Id, int Inventory)>(
                            "SELECT Id, Inventory FROM Products WHERE Id IN @Ids",
                            new { Ids = batch.Select(r => r.ProductId).ToList() }, transaction))
                            .ToDictionary(r => r.Id, r => r.Inventory);
                        var shortItem = batch.FirstOrDefault(r => !available.TryGetValue(r.ProductId, out var inv) || inv < r.Quantity);
                        throw new InvalidOperationException($"Insufficient inventory for product {shortItem.ProductId}");
                    }
                }
            }

            transaction.Commit();
            return order;
        }
        catch
        {
            try { transaction.Rollback(); }
            catch (Exception rollbackError)
            {
                System.Diagnostics.Trace.TraceWarning(
                    "Transaction rollback failed: {0}", rollbackError);
            }
            throw;
        }
    }

    public async Task<IEnumerable<Order>> GetAllOrdersAsync()
    {
        using var conn = await _dbContext.GetConnectionAsync();
        var orders = (await conn.QueryAsync<Order>("SELECT * FROM Orders ORDER BY Timestamp DESC")).ToList();
        if (orders.Count == 0) return orders;

        var items = await conn.QueryAsync<OrderItem>(
            "SELECT * FROM OrderItems WHERE OrderId IN @Ids",
            new { Ids = orders.Select(o => o.Id).ToList() });
        var byOrder = items.GroupBy(i => i.OrderId)
            .ToDictionary(g => g.Key, g => g.ToList());
        foreach (var order in orders)
        {
            order.Items = byOrder.TryGetValue(order.Id, out var list) ? list : new List<OrderItem>();
        }
        return orders;
    }

    public async Task<Order?> GetOrderByIdAsync(string id)
    {
        using var conn = await _dbContext.GetConnectionAsync();
        var order = await conn.QueryFirstOrDefaultAsync<Order>("SELECT * FROM Orders WHERE Id = @Id", new { Id = id });
        if (order != null)
        {
            order.Items = (await conn.QueryAsync<OrderItem>(
                "SELECT * FROM OrderItems WHERE OrderId = @OrderId",
                new { OrderId = id })).ToList();
        }
        return order;
    }

    public async Task<bool> UpdateOrderStatusAsync(string orderId, OrderStatus newStatus)
    {
        using var conn = await _dbContext.GetConnectionAsync();
        using var transaction = conn.BeginTransaction();
        try
        {
            var current = await conn.QueryFirstOrDefaultAsync<Order>(
                "SELECT * FROM Orders WHERE Id = @Id", new { Id = orderId }, transaction);
            if (current == null) return false;

            var affected = await conn.ExecuteAsync(
                "UPDATE Orders SET Status = @Status WHERE Id = @Id",
                new { Id = orderId, Status = (int)newStatus }, transaction);

            // Restore stock when an order is cancelled (but wasn't cancelled before)
            if (InventoryTrackingEnabled && newStatus == OrderStatus.Cancelled && current.Status != OrderStatus.Cancelled)
            {
                var items = await conn.QueryAsync<OrderItem>(
                    "SELECT * FROM OrderItems WHERE OrderId = @OrderId",
                    new { OrderId = orderId }, transaction);
                foreach (var item in items)
                {
                    await conn.ExecuteAsync(
                        "UPDATE Products SET Inventory = Inventory + @Quantity WHERE Id = @Id",
                        new { Id = item.ProductId, Quantity = item.Quantity }, transaction);
                }
            }

            transaction.Commit();
            return affected > 0;
        }
        catch
        {
            try { transaction.Rollback(); }
            catch (Exception rollbackError)
            {
                System.Diagnostics.Trace.TraceWarning(
                    "Transaction rollback failed: {0}", rollbackError);
            }
            throw;
        }
    }

    public async Task<bool> DeleteOrderAsync(string orderId)
    {
        using var conn = await _dbContext.GetConnectionAsync();
        using var transaction = conn.BeginTransaction();
        try
        {
            var current = await conn.QueryFirstOrDefaultAsync<Order>(
                "SELECT * FROM Orders WHERE Id = @Id", new { Id = orderId }, transaction);
            if (current == null) return false;

            // Restore stock unless it was already restored by a cancellation.
            if (InventoryTrackingEnabled && current.Status != OrderStatus.Cancelled)
            {
                var items = await conn.QueryAsync<OrderItem>(
                    "SELECT * FROM OrderItems WHERE OrderId = @OrderId",
                    new { OrderId = orderId }, transaction);
                foreach (var item in items)
                {
                    await conn.ExecuteAsync(
                        "UPDATE Products SET Inventory = Inventory + @Quantity WHERE Id = @Id",
                        new { Id = item.ProductId, Quantity = item.Quantity }, transaction);
                }
            }

            await conn.ExecuteAsync(
                "DELETE FROM OrderItems WHERE OrderId = @OrderId",
                new { OrderId = orderId }, transaction);
            var affected = await conn.ExecuteAsync(
                "DELETE FROM Orders WHERE Id = @Id",
                new { Id = orderId }, transaction);

            transaction.Commit();
            return affected > 0;
        }
        catch
        {
            try { transaction.Rollback(); }
            catch (Exception rollbackError)
            {
                System.Diagnostics.Trace.TraceWarning(
                    "Transaction rollback failed: {0}", rollbackError);
            }
            throw;
        }
    }

    public async Task<DashboardStats> GetDashboardStatsAsync(int lowStockThreshold)
    {
        using var conn = await _dbContext.GetConnectionAsync();
        var orderStats = await conn.QueryFirstAsync<(double TotalRevenue, int CompletedOrders)>(
            "SELECT COALESCE(SUM(Total), 0) AS TotalRevenue, COUNT(*) AS CompletedOrders FROM Orders WHERE Status = @Status",
            new { Status = (int)OrderStatus.Received });
        var productStats = await conn.QueryFirstAsync<(int LowStockCount, int TotalProducts)>(
            "SELECT COALESCE(SUM(CASE WHEN Inventory <= @Threshold THEN 1 ELSE 0 END), 0) AS LowStockCount, COUNT(*) AS TotalProducts FROM Products",
            new { Threshold = lowStockThreshold });

        return new DashboardStats
        {
            TotalRevenue = (decimal)orderStats.TotalRevenue,
            CompletedOrders = orderStats.CompletedOrders,
            LowStockCount = productStats.LowStockCount,
            TotalProducts = productStats.TotalProducts
        };
    }

    public async Task<(decimal TotalRevenue, int OrderCount)> GetOrderSummaryAsync(DateTime start, DateTime end)
    {
        using var conn = await _dbContext.GetConnectionAsync();
        var row = await conn.QueryFirstAsync<(double TotalRevenue, int OrderCount)>(
            "SELECT COALESCE(SUM(Total), 0) AS TotalRevenue, COUNT(*) AS OrderCount FROM Orders WHERE Timestamp >= @Start AND Timestamp <= @End AND Status != @Cancelled",
            new { Start = start, End = end, Cancelled = (int)OrderStatus.Cancelled });
        return ((decimal)row.TotalRevenue, row.OrderCount);
    }

    public async Task<IEnumerable<Order>> GetOrdersByDateRangeAsync(DateTime start, DateTime end)
    {
        using var conn = await _dbContext.GetConnectionAsync();
        var orders = (await conn.QueryAsync<Order>(
            "SELECT * FROM Orders WHERE Timestamp >= @Start AND Timestamp <= @End ORDER BY Timestamp DESC",
            new { Start = start, End = end })).ToList();
        if (orders.Count == 0) return orders;

        var items = await conn.QueryAsync<OrderItem>(
            "SELECT * FROM OrderItems WHERE OrderId IN @Ids",
            new { Ids = orders.Select(o => o.Id).ToList() });
        var byOrder = items.GroupBy(i => i.OrderId)
            .ToDictionary(g => g.Key, g => g.ToList());
        foreach (var order in orders)
        {
            order.Items = byOrder.TryGetValue(order.Id, out var list) ? list : new List<OrderItem>();
        }
        return orders;
    }
}
