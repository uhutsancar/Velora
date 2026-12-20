using System.Text.Json.Serialization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EventBus.Base.Events
{
    /// <summary>
    /// Envelope shared by every event.
    ///
    /// The setters are private, and Newtonsoft (what the bus and the outboxes use) skips
    /// private setters unless the property is marked. Without [JsonProperty] every
    /// deserialisation minted a new Id, so a redelivered or re-published event could
    /// never be recognised as the same one.
    /// </summary>
    public class IntegrationEvent
    {
        [Newtonsoft.Json.JsonProperty]
        [JsonPropertyName("id")]
        public Guid Id { get; private set; }

        [Newtonsoft.Json.JsonProperty]
        [JsonPropertyName("createdDate")]
        public DateTime CreatedDate { get; private set; }

        [Newtonsoft.Json.JsonProperty]
        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; private set; } = 1;

        [Newtonsoft.Json.JsonProperty]
        [JsonPropertyName("correlationId")]
        public Guid CorrelationId { get; private set; }

        [Newtonsoft.Json.JsonProperty]
        [JsonPropertyName("causationId")]
        public Guid? CausationId { get; private set; }


        public IntegrationEvent()
        {
            Id = Guid.NewGuid();
            CreatedDate = DateTime.UtcNow;
            CorrelationId = Id;
        }



        [JsonConstructor]
        public IntegrationEvent(Guid id, DateTime createdDate)
        {
            Id = id;
            CreatedDate = createdDate.Kind == DateTimeKind.Utc ? createdDate : createdDate.ToUniversalTime();
            CorrelationId = id;
        }

        public void SetContext(Guid correlationId, Guid? causationId = null)
        {
            CorrelationId = correlationId == Guid.Empty ? Id : correlationId;
            CausationId = causationId;
        }
    }
}
