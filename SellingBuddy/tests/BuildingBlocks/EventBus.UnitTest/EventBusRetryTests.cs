using EventBus.Base;
using EventBus.Base.Abstraction;
using EventBus.Base.Events;
using EventBus.Factory;
using EventBus.RabbitMQ;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace EventBus.UnitTest;

/// <summary>
/// Failure path of the RabbitMQ transport. Uses the same VELORA_RABBITMQ_* variables as
/// <see cref="EventBusTests"/> and is inconclusive without a broker.
/// </summary>
[TestClass]
public sealed class EventBusRetryTests
{
    private const string App = "EventBus.RetryTest";
    private const string Queue = App + ".RetryProbe";
    private const int MaxRetries = 2;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly ConnectionFactory factory = new()
    {
        HostName = Environment.GetEnvironmentVariable("VELORA_RABBITMQ_HOST") ?? "localhost",
        Port = int.TryParse(Environment.GetEnvironmentVariable("VELORA_RABBITMQ_PORT"), out var port) ? port : 5672,
        UserName = Environment.GetEnvironmentVariable("VELORA_RABBITMQ_USER") ?? "guest",
        Password = Environment.GetEnvironmentVariable("VELORA_RABBITMQ_PASSWORD") ?? "guest"
    };

    [TestMethod]
    public async Task Failed_message_is_retried_until_it_succeeds()
    {
        using var bus = Start(failures: MaxRetries);
        var published = new RetryProbeIntegrationEvent();

        bus.Publish(published);

        await WaitUntil(() => RetryProbeHandler.Attempts.Count == MaxRetries + 1);
        Assert.IsTrue(RetryProbeHandler.Attempts.All(id => id == published.Id), "Every attempt must carry the original id.");
        Assert.AreEqual(0u, DeadLetters());
    }

    [TestMethod]
    public async Task Exhausted_message_is_dead_lettered_and_can_be_replayed()
    {
        using var bus = Start(failures: MaxRetries + 1);

        bus.Publish(new RetryProbeIntegrationEvent());

        await WaitUntil(() => DeadLetters() == 1);
        Assert.AreEqual(MaxRetries + 1, RetryProbeHandler.Attempts.Count);

        Assert.AreEqual(1u, DeadLetterReplayer.Replay(factory, Queue));

        await WaitUntil(() => RetryProbeHandler.Attempts.Count == MaxRetries + 2);
        Assert.AreEqual(0u, DeadLetters());
    }

    [TestMethod]
    public void Event_without_a_subscriber_is_reported_as_unroutable()
    {
        using var bus = Start(failures: 0);

        Assert.ThrowsExactly<UnroutableEventException>(() => bus.Publish(new NobodyListensIntegrationEvent()));
    }

    [TestMethod]
    public void Retired_subscription_no_longer_receives_the_event()
    {
        using var bus = Start(failures: 0);

        bus.RetireSubscription("RetryProbe");
        bus.RetireSubscription("NeverExisted");

        Assert.ThrowsExactly<UnroutableEventException>(() => bus.Publish(new RetryProbeIntegrationEvent()));
    }

    private IEventBus Start(int failures)
    {
        RetryProbeHandler.Reset(failures);

        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddConsole());
        services.AddTransient<RetryProbeHandler>();

        try
        {
            using (var connection = factory.CreateConnection())
            using (var channel = connection.CreateModel())
            {
                channel.QueueDelete(Queue);
                channel.QueueDelete(RabbitMQTopology.RetryQueue(Queue));
                channel.QueueDelete(RabbitMQTopology.DeadLetterQueue(Queue));
            }

            var bus = EventBusFactory.Create(new EventBusConfig
            {
                ConnectionRetryCount = 2,
                MaxRetryAttempts = MaxRetries,
                RetryDelaySeconds = 1,
                SubscriberClientAppName = App,
                DefaultTopicName = "EventBusRetryTest",
                Connection = factory
            }, services.BuildServiceProvider());

            bus.Subscribe<RetryProbeIntegrationEvent, RetryProbeHandler>();
            return bus;
        }
        catch (Exception ex) when (ex is not AssertFailedException)
        {
            Assert.Inconclusive($"Broker is not reachable, skipping: {ex.Message}");
            throw;
        }
    }

    private uint DeadLetters()
    {
        using var connection = factory.CreateConnection();
        using var channel = connection.CreateModel();
        return channel.QueueDeclarePassive(RabbitMQTopology.DeadLetterQueue(Queue)).MessageCount;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail("Condition was not met in time.");
            await Task.Delay(100);
        }
    }
}

public sealed class RetryProbeIntegrationEvent : IntegrationEvent;

public sealed class NobodyListensIntegrationEvent : IntegrationEvent;

public sealed class RetryProbeHandler : IIntegrationEventHandler<RetryProbeIntegrationEvent>
{
    private static int failuresLeft;

    public static System.Collections.Concurrent.ConcurrentQueue<Guid> Attempts { get; } = new();

    public static void Reset(int failures)
    {
        failuresLeft = failures;
        Attempts.Clear();
    }

    public Task Handle(RetryProbeIntegrationEvent @event)
    {
        Attempts.Enqueue(@event.Id);

        return Interlocked.Decrement(ref failuresLeft) >= 0
            ? Task.FromException(new InvalidOperationException("Probe failure."))
            : Task.CompletedTask;
    }
}
