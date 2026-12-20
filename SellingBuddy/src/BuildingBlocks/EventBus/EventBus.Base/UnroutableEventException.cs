using System;

namespace EventBus.Base
{
    /// <summary>
    /// The broker is healthy but no queue is bound for this event. Unlike a connection
    /// failure this concerns one event only, so an outbox can step over it and keep
    /// publishing the rest.
    /// </summary>
    public sealed class UnroutableEventException : Exception
    {
        public UnroutableEventException(string eventName, string reason)
            : base($"Event '{eventName}' was returned as unroutable ({reason}).")
        {
        }
    }
}
