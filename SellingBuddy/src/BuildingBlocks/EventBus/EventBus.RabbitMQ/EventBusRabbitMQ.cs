using EventBus.Base;
using EventBus.Base.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Polly;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System;
using System.Net.Sockets;
using System.Text;

namespace EventBus.RabbitMQ
{
    public class EventBusRabbitMQ : BaseEventBus
    {
        private readonly ILogger<EventBusRabbitMQ> logger;
        private readonly RabbitMQPersistentConnection persistentConnection;
        private readonly IConnectionFactory connectionFactory;

        /// <summary>Channel used exclusively for consuming (RabbitMQ IModel is not thread-safe).</summary>
        private IModel consumerChannel;

        /// <summary>Serializes publish/confirm operations and BasicReturn bookkeeping.</summary>
        private readonly object publishLock = new();
        private readonly ConcurrentDictionary<string, string> returnedMessages = new();

        public EventBusRabbitMQ(EventBusConfig config, IServiceProvider serviceProvider) : base(config, serviceProvider)
        {
            logger = serviceProvider.GetRequiredService<ILogger<EventBusRabbitMQ>>();
            connectionFactory = config.Connection as IConnectionFactory ?? new ConnectionFactory();

            persistentConnection = new RabbitMQPersistentConnection(connectionFactory, config.ConnectionRetryCount);

            consumerChannel = CreateChannel();
            consumerChannel.BasicQos(prefetchSize: 0, prefetchCount: config.PrefetchCount, global: false);
            SubsManager.OnEventRemoved += SubsManager_OnEventRemoved;
        }

        private string DeadLetterExchangeName =>
            $"{EventBusConfig.DefaultTopicName}.{EventBusConfig.SubscriberClientAppName}{RabbitMQTopology.DeadLetterSuffix}";

        private IModel CreateChannel()
        {
            if (!persistentConnection.IsConnected)
                persistentConnection.TryConnect();

            var channel = persistentConnection.CreateModel();

            channel.ExchangeDeclare(exchange: EventBusConfig.DefaultTopicName, type: "direct", durable: true);
            channel.ExchangeDeclare(exchange: DeadLetterExchangeName, type: "direct", durable: true);

            return channel;
        }

        private IModel CreatePublisherChannel()
        {
            var channel = CreateChannel();
            channel.ConfirmSelect();
            channel.BasicReturn += (_, args) =>
            {
                var messageId = args.BasicProperties?.MessageId;
                if (!string.IsNullOrWhiteSpace(messageId))
                    returnedMessages[messageId] = $"{args.ReplyCode} {args.ReplyText}";
            };
            return channel;
        }

        private void SubsManager_OnEventRemoved(object? sender, string eventName)
        {
            eventName = ProcessEventName(eventName);

            if (!persistentConnection.IsConnected)
                persistentConnection.TryConnect();

            consumerChannel.QueueUnbind(queue: GetSubName(eventName),
                exchange: EventBusConfig.DefaultTopicName,
                routingKey: eventName);

            if (SubsManager.IsEmpty)
                consumerChannel.Close();
        }

        public override void Publish(IntegrationEvent @event)
        {
            using var activity = EventBusDiagnostics.ActivitySource.StartActivity(
                $"publish {@event.GetType().Name}", ActivityKind.Producer);
            activity?.SetTag("messaging.system", "rabbitmq");
            activity?.SetTag("messaging.message.id", @event.Id);
            if (!persistentConnection.IsConnected)
                persistentConnection.TryConnect();

            var policy = Policy.Handle<BrokerUnreachableException>()
                .Or<SocketException>()
                .Or<AlreadyClosedException>()
                .Or<OperationInterruptedException>()
                .WaitAndRetry(EventBusConfig.ConnectionRetryCount,
                    retryAttempt => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt)));

            var eventName = ProcessEventName(@event.GetType().Name);

            var message = JsonConvert.SerializeObject(@event);
            var body = Encoding.UTF8.GetBytes(message);

            policy.Execute(() => PublishConfirmed(
                exchange: EventBusConfig.DefaultTopicName,
                routingKey: eventName,
                body: body,
                createProperties: channel =>
                {
                    var properties = channel.CreateBasicProperties();
                    properties.DeliveryMode = 2; // persistent
                    properties.MessageId = @event.Id.ToString();
                    properties.ContentType = "application/json";
                    properties.Headers = new Dictionary<string, object>();
                    if (Activity.Current?.Id is { } traceParent)
                        properties.Headers[RabbitMQTopology.TraceParentHeader] = Encoding.UTF8.GetBytes(traceParent);

                    return properties;
                }));
        }

        /// <summary>Publishes one message and returns only after the broker has taken it.</summary>
        private void PublishConfirmed(
            string exchange,
            string routingKey,
            ReadOnlyMemory<byte> body,
            Func<IModel, IBasicProperties> createProperties)
        {
            lock (publishLock)
            {
                // Publisher-confirm state is channel-local. Keeping this channel across
                // automatic connection recovery can leave a waiter attached to the old
                // delivery sequence and stall a consumer that publishes its result.
                // A short-lived channel gives every attempt a fresh confirm sequence.
                using var channel = CreatePublisherChannel();

                var properties = createProperties(channel);

                returnedMessages.TryRemove(properties.MessageId, out _);
                channel.BasicPublish(
                    exchange: exchange,
                    routingKey: routingKey,
                    mandatory: true,
                    basicProperties: properties,
                    body: body);

                channel.WaitForConfirmsOrDie(
                    TimeSpan.FromSeconds(EventBusConfig.PublisherConfirmTimeoutSeconds));

                if (returnedMessages.TryRemove(properties.MessageId, out var returnReason))
                    throw new UnroutableEventException(routingKey, returnReason);
            }
        }

        public override void Subscribe<T, TH>()
        {
            var eventName = ProcessEventName(typeof(T).Name);

            if (SubsManager.HasSubscriptionsForEvent(eventName))
            {
                // Another handler for the same event: register it, the consumer is already running.
                SubsManager.AddSubscription<T, TH>();
                return;
            }

            if (!persistentConnection.IsConnected)
                persistentConnection.TryConnect();

            var queueName = GetSubName(eventName);

            DeclareSubscriberQueue(queueName, eventName);

            consumerChannel.QueueBind(queue: queueName,
                exchange: EventBusConfig.DefaultTopicName,
                routingKey: eventName);

            SubsManager.AddSubscription<T, TH>();
            StartBasicConsume(eventName);
        }

        public override void UnSubscribe<T, TH>()
        {
            SubsManager.RemoveSubscription<T, TH>();
        }

        /// <summary>
        /// Unbinds a queue this service no longer consumes. Queues are durable, so one left
        /// bound after its handler is removed would keep filling up with nobody reading it.
        /// Messages already in it are kept for an operator to inspect.
        /// </summary>
        public override void RetireSubscription(string eventName)
        {
            eventName = ProcessEventName(eventName);
            var queueName = GetSubName(eventName);

            using var channel = CreateChannel();

            try
            {
                var queue = channel.QueueDeclarePassive(queueName);
                channel.QueueUnbind(queueName, EventBusConfig.DefaultTopicName, eventName);

                if (queue.MessageCount > 0)
                    logger.LogWarning(
                        "Retired queue {QueueName} still holds {MessageCount} unprocessed messages.",
                        queueName, queue.MessageCount);
            }
            catch (OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode == 404)
            {
                // A fresh broker never had this queue.
            }
        }

        /// <summary>
        /// Declares the subscriber queue with its retry queue and dead-letter policy.
        ///
        /// RabbitMQ rejects a re-declare whose arguments differ from the existing
        /// queue (406 PRECONDITION_FAILED), which is exactly what happens on an
        /// upgrade from a build that had no DLQ. Rather than crash the service on
        /// start-up, fall back to the existing definition and tell the operator how
        /// to enable dead-lettering.
        /// </summary>
        private void DeclareSubscriberQueue(string queueName, string eventName)
        {
            var deadLetterQueueName = RabbitMQTopology.DeadLetterQueue(queueName);

            try
            {
                consumerChannel.QueueDeclare(
                    queue: deadLetterQueueName,
                    durable: true,
                    exclusive: false,
                    autoDelete: false,
                    arguments: null);

                consumerChannel.QueueBind(
                    queue: deadLetterQueueName,
                    exchange: DeadLetterExchangeName,
                    routingKey: eventName);

                // Nothing consumes this queue. Messages expire out of it straight back into
                // the subscriber queue. The delay is set per message rather than as a queue
                // argument, so changing it never clashes with an existing declaration.
                consumerChannel.QueueDeclare(
                    queue: RabbitMQTopology.RetryQueue(queueName),
                    durable: true,
                    exclusive: false,
                    autoDelete: false,
                    arguments: new Dictionary<string, object>
                    {
                        ["x-dead-letter-exchange"] = string.Empty,
                        ["x-dead-letter-routing-key"] = queueName
                    });

                consumerChannel.QueueDeclare(
                    queue: queueName,
                    durable: true,
                    exclusive: false,
                    autoDelete: false,
                    arguments: new Dictionary<string, object>
                    {
                        ["x-dead-letter-exchange"] = DeadLetterExchangeName,
                        ["x-dead-letter-routing-key"] = eventName
                    });
            }
            catch (OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode == 406)
            {
                throw new InvalidOperationException(
                    $"Queue '{queueName}' has an incompatible topology. " +
                    "Refusing to start without the required dead-letter policy; migrate or recreate the queue.", ex);
            }
        }

        private void StartBasicConsume(string eventName)
        {
            if (consumerChannel == null) return;

            var queueName = GetSubName(eventName);
            var consumer = new EventingBasicConsumer(consumerChannel);

            // The event name comes from the subscription, not from the routing key: a message
            // coming back from the retry queue is routed by queue name.
            consumer.Received += (_, eventArgs) => Consumer_Received(eventName, queueName, eventArgs);

            consumerChannel.BasicConsume(
                queue: queueName,
                autoAck: false,
                consumer: consumer);
        }

        private void Consumer_Received(string eventName, string queueName, BasicDeliverEventArgs eventArgs)
        {
            var message = Encoding.UTF8.GetString(eventArgs.Body.Span);

            var parentContext = default(ActivityContext);
            if (eventArgs.BasicProperties.Headers?.TryGetValue(RabbitMQTopology.TraceParentHeader, out var rawTraceParent) == true &&
                rawTraceParent is byte[] traceParentBytes)
            {
                ActivityContext.TryParse(Encoding.UTF8.GetString(traceParentBytes), null, out parentContext);
            }

            using var activity = EventBusDiagnostics.ActivitySource.StartActivity(
                $"consume {eventName}", ActivityKind.Consumer, parentContext);
            activity?.SetTag("messaging.system", "rabbitmq");
            activity?.SetTag("messaging.destination.name", eventArgs.Exchange);
            activity?.SetTag("messaging.rabbitmq.routing_key", eventArgs.RoutingKey);
            activity?.SetTag("messaging.message.id", eventArgs.BasicProperties.MessageId);

            try
            {
                // The RabbitMQ dispatcher thread is synchronous; blocking here preserves
                // ordering per consumer and guarantees ack/nack happens exactly once.
                ProcessEvent(eventName, message).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);

                if (TryScheduleRetry(eventName, queueName, eventArgs, ex))
                    consumerChannel.BasicAck(eventArgs.DeliveryTag, multiple: false);
                else
                    // requeue:false -> the broker routes the message to the configured dead-letter exchange.
                    consumerChannel.BasicNack(eventArgs.DeliveryTag, multiple: false, requeue: false);

                return;
            }

            consumerChannel.BasicAck(eventArgs.DeliveryTag, multiple: false);
        }

        /// <summary>
        /// Parks a failed message in the retry queue. Returns false when its attempts are
        /// used up, or the retry queue did not take it, and it has to be dead-lettered.
        /// </summary>
        private bool TryScheduleRetry(string eventName, string queueName, BasicDeliverEventArgs eventArgs, Exception failure)
        {
            var messageId = eventArgs.BasicProperties.MessageId;
            var attempt = RabbitMQTopology.ReadAttempt(eventArgs.BasicProperties) + 1;

            if (attempt > EventBusConfig.MaxRetryAttempts)
            {
                logger.LogError(failure,
                    "Handling {EventName} {MessageId} failed after {Retries} retries, moved to {DeadLetterQueue}.",
                    eventName, messageId, EventBusConfig.MaxRetryAttempts, RabbitMQTopology.DeadLetterQueue(queueName));
                return false;
            }

            var delay = TimeSpan.FromSeconds(EventBusConfig.RetryDelaySeconds);

            try
            {
                PublishConfirmed(
                    exchange: string.Empty,
                    routingKey: RabbitMQTopology.RetryQueue(queueName),
                    body: eventArgs.Body,
                    createProperties: channel =>
                    {
                        var properties = RabbitMQTopology.CopyIdentity(channel, eventArgs.BasicProperties);
                        properties.Expiration = ((long)delay.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
                        properties.Headers[RabbitMQTopology.AttemptHeader] = attempt;
                        return properties;
                    });
            }
            catch (Exception retryFailure)
            {
                logger.LogError(new AggregateException(failure, retryFailure),
                    "Handling {EventName} {MessageId} failed and the retry could not be scheduled, moved to {DeadLetterQueue}.",
                    eventName, messageId, RabbitMQTopology.DeadLetterQueue(queueName));
                return false;
            }

            logger.LogWarning(failure,
                "Handling {EventName} {MessageId} failed, retry {Attempt}/{MaxAttempts} in {Delay}.",
                eventName, messageId, attempt, EventBusConfig.MaxRetryAttempts, delay);
            return true;
        }

        public override void Dispose()
        {
            SubsManager.OnEventRemoved -= SubsManager_OnEventRemoved;

            if (consumerChannel?.IsOpen == true) consumerChannel.Close();
            persistentConnection.Dispose();

            base.Dispose();
        }
    }
}
