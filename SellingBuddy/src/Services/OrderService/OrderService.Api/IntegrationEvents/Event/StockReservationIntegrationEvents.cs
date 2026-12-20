using EventBus.Base.Events;

namespace OrderService.Api.IntegrationEvents.Events;

public sealed class StockReservationConfirmedIntegrationEvent : IntegrationEvent
{
    public Guid OrderId { get; set; }

    /// <summary>When CatalogService gives the stock back if the order is still unpaid.</summary>
    public DateTimeOffset? ExpiresAtUtc { get; set; }
}

public sealed class StockReservationRejectedIntegrationEvent : IntegrationEvent
{
    public Guid OrderId { get; set; }
    public string Reason { get; set; } = default!;
}
