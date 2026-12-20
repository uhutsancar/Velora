using EventBus.Base.Events;

namespace CatalogService.Api.IntegrationEvents.Events
{
    /// <summary>Published whenever the effective selling price of a product changes.</summary>
    public class ProductPriceChangedIntegrationEvent : IntegrationEvent
    {
        public ProductPriceChangedIntegrationEvent()
        {
        }

        public ProductPriceChangedIntegrationEvent(int productId, decimal newPrice, decimal oldPrice)
        {
            ProductId = productId;
            NewPrice = newPrice;
            OldPrice = oldPrice;
        }

        public int ProductId { get; set; }

        public decimal NewPrice { get; set; }

        public decimal OldPrice { get; set; }
    }

    /// <summary>Published whenever the sellable stock of a product changes.</summary>
    public class ProductStockChangedIntegrationEvent : IntegrationEvent
    {
        public ProductStockChangedIntegrationEvent()
        {
        }

        public ProductStockChangedIntegrationEvent(int productId, int newStock, int oldStock, long aggregateVersion)
        {
            ProductId = productId;
            NewStock = newStock;
            OldStock = oldStock;
            AggregateVersion = aggregateVersion;
        }

        public int ProductId { get; set; }

        public int NewStock { get; set; }

        public int OldStock { get; set; }

        /// <summary>
        /// Version of the product's stock, not of this schema. The event carries a snapshot and
        /// delivery order is not guaranteed, so whoever stores it has to write with
        /// <c>WHERE Version &lt; @AggregateVersion</c>.
        /// </summary>
        public long AggregateVersion { get; set; }
    }

    /// <summary>
    /// Raised when an order was paid but its stock was no longer held. Needs a refund or a
    /// manual decision.
    /// </summary>
    public class StockSettlementFailedIntegrationEvent : IntegrationEvent
    {
        public StockSettlementFailedIntegrationEvent()
        {
        }

        public StockSettlementFailedIntegrationEvent(Guid orderId, string orderNumber, decimal totalAmount, string reason)
        {
            OrderId = orderId;
            OrderNumber = orderNumber;
            TotalAmount = totalAmount;
            Reason = reason;
        }

        public Guid OrderId { get; set; }

        public string OrderNumber { get; set; } = default!;

        public decimal TotalAmount { get; set; }

        public string Reason { get; set; } = default!;
    }

    // ---- Contracts owned by other services, mirrored here so this service can subscribe ----

    /// <summary>
    /// Mirror of the event OrderService publishes once an order is saved. Property names must
    /// stay identical: the bus matches on the event name and deserialises by shape.
    /// </summary>
    public class OrderAwaitingValidationIntegrationEvent : IntegrationEvent
    {
        public Guid OrderId { get; set; }

        public string UserId { get; set; } = default!;

        public string? CouponCode { get; set; }

        public List<OrderStockItem> Items { get; set; } = new();
    }

    public class OrderStockItem
    {
        public int ProductId { get; set; }

        /// <summary>Optional variant selected in the storefront.</summary>
        public int? VariantId { get; set; }

        public int Quantity { get; set; }
    }

    public class StockReservationConfirmedIntegrationEvent : IntegrationEvent
    {
        public StockReservationConfirmedIntegrationEvent() { }
        public StockReservationConfirmedIntegrationEvent(Guid orderId, DateTimeOffset expiresAtUtc)
        {
            OrderId = orderId;
            ExpiresAtUtc = expiresAtUtc;
        }
        public Guid OrderId { get; set; }

        /// <summary>The hold ends here; a payment taken later has no stock behind it.</summary>
        public DateTimeOffset ExpiresAtUtc { get; set; }
    }

    public class StockReservationRejectedIntegrationEvent : IntegrationEvent
    {
        public StockReservationRejectedIntegrationEvent() { }
        public StockReservationRejectedIntegrationEvent(Guid orderId, string reason)
        {
            OrderId = orderId;
            Reason = reason;
        }
        public Guid OrderId { get; set; }
        public string Reason { get; set; } = default!;
    }

    public class OrderPaymentFailedIntegrationEvent : IntegrationEvent
    {
        public Guid OrderId { get; set; }
        public string? OrderNumber { get; set; }
        public string? ErrorMessage { get; set; }
    }

    /// <summary>Mirror of the event OrderService publishes once payment succeeds.</summary>
    public class OrderPaidIntegrationEvent : IntegrationEvent
    {
        public Guid OrderId { get; set; }

        public string OrderNumber { get; set; } = default!;

        public string? UserId { get; set; }

        public string? CouponCode { get; set; }

        public decimal DiscountAmount { get; set; }

        public decimal TotalAmount { get; set; }
    }
}
