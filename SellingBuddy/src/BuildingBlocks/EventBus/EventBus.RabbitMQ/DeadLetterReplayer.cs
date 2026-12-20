using RabbitMQ.Client;
using System;

namespace EventBus.RabbitMQ
{
    /// <summary>Moves dead-lettered messages back to the queue they failed in.</summary>
    public static class DeadLetterReplayer
    {
        private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Replays at most <paramref name="max"/> messages and returns how many moved. A
        /// message leaves the dead-letter queue only after the broker confirmed the copy,
        /// so an interrupted run can duplicate a message but never lose one.
        /// </summary>
        public static uint Replay(IConnectionFactory factory, string queueName, uint max = uint.MaxValue)
        {
            using var connection = factory.CreateConnection();
            using var channel = connection.CreateModel();

            // Both throw when missing, which is the right answer to a mistyped queue name.
            channel.QueueDeclarePassive(queueName);
            var deadLetterQueue = RabbitMQTopology.DeadLetterQueue(queueName);

            // Bounded by the depth at the start: a message that fails again comes back to
            // the same queue and must not be replayed in a loop.
            var remaining = Math.Min(channel.QueueDeclarePassive(deadLetterQueue).MessageCount, max);
            uint moved = 0;

            channel.ConfirmSelect();

            while (moved < remaining && channel.BasicGet(deadLetterQueue, autoAck: false) is { } message)
            {
                channel.BasicPublish(
                    exchange: string.Empty,
                    routingKey: queueName,
                    mandatory: true,
                    basicProperties: RabbitMQTopology.CopyIdentity(channel, message.BasicProperties),
                    body: message.Body);
                channel.WaitForConfirmsOrDie(ConfirmTimeout);
                channel.BasicAck(message.DeliveryTag, multiple: false);
                moved++;
            }

            return moved;
        }
    }
}
