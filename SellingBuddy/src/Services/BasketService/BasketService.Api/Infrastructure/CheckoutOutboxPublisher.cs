using BasketService.Api.Core.Application.Repository;
using EventBus.Base.Abstraction;

namespace BasketService.Api.Infrastructure;

/// <summary>
/// Delivers accepted checkouts to the broker. The endpoint only writes to Redis, so a crash
/// or a broker outage after the customer got their 202 delays the order instead of losing it.
/// Delivery is at least once; every consumer keys its work on the checkout id.
/// </summary>
public sealed class CheckoutOutboxPublisher : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan FailureDelay = TimeSpan.FromSeconds(5);

    private readonly IServiceScopeFactory scopes;
    private readonly IEventBus eventBus;
    private readonly ILogger<CheckoutOutboxPublisher> logger;

    public CheckoutOutboxPublisher(
        IServiceScopeFactory scopes,
        IEventBus eventBus,
        ILogger<CheckoutOutboxPublisher> logger)
    {
        this.scopes = scopes;
        this.eventBus = eventBus;
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = PollInterval;

            try
            {
                await PublishPending(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Checkout outbox pass failed, retrying in {Delay}.", FailureDelay);
                delay = FailureDelay;
            }

            await Task.Delay(delay, stoppingToken);
        }
    }

    private async Task PublishPending(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IBasketRepository>();
        var pending = await repository.LeasePendingCheckoutsAsync();

        for (var index = 0; index < pending.Count; index++)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                eventBus.Publish(pending[index]);
            }
            catch
            {
                // This one and everything after it is still unpublished; without the release
                // it would have to wait for the leases to run out.
                foreach (var unpublished in pending.Skip(index))
                    await repository.ReleasePendingCheckoutAsync(unpublished.CheckoutId);
                throw;
            }

            await repository.CompletePendingCheckoutAsync(pending[index].CheckoutId);
        }
    }
}
