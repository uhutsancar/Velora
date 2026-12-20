using OrderService.Application.Interfaces.Repositories;
using OrderService.Domain.AggregateModels.OrderAggregate;

namespace OrderService.Api.IntegrationEvents.EventHandlers;

internal static class OrderLookupExtensions
{
    /// <summary>
    /// Loads the order an event refers to and throws when it is missing. Returning quietly
    /// would acknowledge the message and lose it for good; throwing lets the bus retry it
    /// and, if the order never shows up, dead-letter it with an error in the log.
    /// </summary>
    public static async Task<Order> GetForEventAsync(this IOrderRepository orders, Guid orderId, string eventName) =>
        await orders.GetWithItemsAsync(orderId)
        ?? throw new InvalidOperationException($"{eventName} arrived for order {orderId}, which does not exist.");
}
