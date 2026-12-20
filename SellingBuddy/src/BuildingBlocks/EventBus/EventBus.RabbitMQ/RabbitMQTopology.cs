using RabbitMQ.Client;
using System;
using System.Collections.Generic;

namespace EventBus.RabbitMQ
{
    /// <summary>
    /// Names and headers shared by the consumer, its retry queue and the dead-letter
    /// replay. A failing message travels:
    ///
    ///   queue -> queue.retry (waits, then expires back into queue) -> ... -> queue.dlx
    /// </summary>
    public static class RabbitMQTopology
    {
        public const string DeadLetterSuffix = ".dlx";
        public const string RetrySuffix = ".retry";

        /// <summary>How many delayed redeliveries the message has already had.</summary>
        public const string AttemptHeader = "x-velora-attempt";

        public const string TraceParentHeader = "traceparent";

        public static string DeadLetterQueue(string queueName) => queueName + DeadLetterSuffix;

        public static string RetryQueue(string queueName) => queueName + RetrySuffix;

        public static int ReadAttempt(IBasicProperties? properties) =>
            properties?.Headers?.TryGetValue(AttemptHeader, out var value) == true && value is not null
                ? Convert.ToInt32(value)
                : 0;

        /// <summary>
        /// Copies what identifies the message onto a fresh set of properties. Broker-owned
        /// x-death headers are left behind on purpose, and so is the attempt counter:
        /// the caller decides whether this is another attempt or a fresh start.
        /// </summary>
        public static IBasicProperties CopyIdentity(IModel channel, IBasicProperties source)
        {
            var properties = channel.CreateBasicProperties();
            properties.DeliveryMode = 2; // persistent
            properties.ContentType = source.ContentType ?? "application/json";
            properties.MessageId = string.IsNullOrWhiteSpace(source.MessageId)
                ? Guid.NewGuid().ToString()
                : source.MessageId;
            properties.Headers = new Dictionary<string, object>();

            if (source.Headers?.TryGetValue(TraceParentHeader, out var traceParent) == true && traceParent is not null)
                properties.Headers[TraceParentHeader] = traceParent;

            return properties;
        }
    }
}
