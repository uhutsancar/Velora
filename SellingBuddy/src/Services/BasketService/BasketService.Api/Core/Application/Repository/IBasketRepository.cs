using BasketService.Api.Core.Domain.Models;
using BasketService.Api.IntegrationEvents.Events;

namespace BasketService.Api.Core.Application.Repository
{
    public interface IBasketRepository
    {
        Task<CustomerBasket?> GetBasketAsync(string customerId);

        Task<CustomerBasket?> UpdateBasketAsync(CustomerBasket basket);

        Task<bool> DeleteBasketAsync(string customerId);

        /// <summary>
        /// Clears the basket a checkout was made from, once per checkout. A redelivered event
        /// must not empty the basket the customer has started since.
        /// </summary>
        Task ClearCheckedOutBasketAsync(string customerId, Guid checkoutId);

        Task<CustomerWishlist> GetWishlistAsync(string customerId);

        Task<CustomerWishlist> UpdateWishlistAsync(CustomerWishlist wishlist);

        /// <summary>
        /// Accepts a checkout: marks the request id as processed and stores its event in the
        /// outbox, in one atomic step. From then on the event survives a crash of this
        /// process. Returns false when the same id was already accepted.
        /// </summary>
        Task<bool> TryAcceptCheckoutAsync(string customerId, string requestId, string requestHash, OrderCreatedIntegrationEvent message);

        /// <summary>
        /// Accepted checkouts that have not reached the broker yet, leased to this caller so
        /// replicas do not all publish the same ones.
        /// </summary>
        Task<IReadOnlyList<OrderCreatedIntegrationEvent>> LeasePendingCheckoutsAsync();

        /// <summary>Removes a checkout from the outbox after the broker confirmed it.</summary>
        Task CompletePendingCheckoutAsync(Guid checkoutId);

        /// <summary>Gives a checkout that could not be published back to the outbox.</summary>
        Task ReleasePendingCheckoutAsync(Guid checkoutId);

        Task<string?> GetCheckoutHashAsync(string customerId, string requestId);

        Task<string?> TryAcquireCheckoutLockAsync(string customerId, string requestId);

        Task ReleaseCheckoutLockAsync(string customerId, string requestId, string lockToken);
    }
}
