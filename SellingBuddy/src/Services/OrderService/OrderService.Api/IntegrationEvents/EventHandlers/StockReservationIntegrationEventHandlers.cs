using EventBus.Base.Abstraction;
using OrderService.Api.IntegrationEvents.Events;
using OrderService.Application.IntegrationEvents;
using OrderService.Application.Interfaces.Repositories;
using OrderService.Domain.AggregateModels.OrderAggregate;

namespace OrderService.Api.IntegrationEvents.EventHandlers;

public sealed class StockReservationConfirmedIntegrationEventHandler
    : IIntegrationEventHandler<StockReservationConfirmedIntegrationEvent>
{
    private readonly IOrderRepository orders;
    private readonly IIntegrationEventOutbox outbox;
    private readonly ILogger<StockReservationConfirmedIntegrationEventHandler> logger;

    public StockReservationConfirmedIntegrationEventHandler(
        IOrderRepository orders,
        IIntegrationEventOutbox outbox,
        ILogger<StockReservationConfirmedIntegrationEventHandler> logger)
    {
        this.orders = orders;
        this.outbox = outbox;
        this.logger = logger;
    }

    public async Task Handle(StockReservationConfirmedIntegrationEvent @event)
    {
        var order = await orders.GetForEventAsync(@event.OrderId, nameof(StockReservationConfirmedIntegrationEvent));
        if (!order.IsAwaitingStock)
        {
            logger.LogInformation("Stock confirmation for order {OrderNumber} ignored, it is already in status {StatusId}.",
                order.OrderNumber, order.OrderStatusId);
            return;
        }

        order.SetStockConfirmedStatus();
        outbox.Enqueue(new OrderStartedIntegrationEvent(
            order.Id,
            order.OrderNumber,
            order.UserId,
            order.UserName,
            order.TotalAmount,
            order.Currency,
            order.PaymentProvider,
            order.PaymentMethodToken,
            @event.ExpiresAtUtc));
        orders.Update(order);
        await orders.UnitOfWork.SaveEntitiesAsync();
    }
}

public sealed class StockReservationRejectedIntegrationEventHandler
    : IIntegrationEventHandler<StockReservationRejectedIntegrationEvent>
{
    private readonly IOrderRepository orders;

    public StockReservationRejectedIntegrationEventHandler(IOrderRepository orders) => this.orders = orders;

    public async Task Handle(StockReservationRejectedIntegrationEvent @event)
    {
        var order = await orders.GetForEventAsync(@event.OrderId, nameof(StockReservationRejectedIntegrationEvent));
        if (order.OrderStatusId == OrderStatus.Cancelled.Id)
            return;

        // A late rejection cannot undo money movement. It requires reconciliation.
        if (order.IsPaymentCaptured)
            throw new InvalidOperationException($"Late stock rejection for paid order {order.Id}.");

        order.SetCancelledStatus($"Stock reservation rejected: {@event.Reason}");
        orders.Update(order);
        await orders.UnitOfWork.SaveEntitiesAsync();
    }
}
