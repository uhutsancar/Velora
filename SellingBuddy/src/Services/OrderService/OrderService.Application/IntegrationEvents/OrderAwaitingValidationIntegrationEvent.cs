using EventBus.Base.Events;

namespace OrderService.Application.IntegrationEvents
{
    /// <summary>
    /// Asks CatalogService to reserve stock for an order that is already in the database.
    ///
    /// It goes through the outbox in the same transaction as the order. Catalog used to
    /// listen to the checkout event directly, in parallel with this service, so its answer
    /// could arrive before the order existed and was dropped.
    /// </summary>
    public class OrderAwaitingValidationIntegrationEvent : IntegrationEvent
    {
        public OrderAwaitingValidationIntegrationEvent()
        {
        }

        public OrderAwaitingValidationIntegrationEvent(Guid orderId, string? userId, string? couponCode, List<OrderStockItem> items)
        {
            OrderId = orderId;
            UserId = userId;
            CouponCode = couponCode;
            Items = items;
        }

        public Guid OrderId { get; set; }

        public string? UserId { get; set; }

        public string? CouponCode { get; set; }

        public List<OrderStockItem> Items { get; set; } = new();
    }

    public class OrderStockItem
    {
        public int ProductId { get; set; }

        public int? VariantId { get; set; }

        public int Quantity { get; set; }
    }
}
