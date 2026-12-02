using System.Text.Json;
using MartinDrozdik.DDD.Extensions;
using MartinDrozdik.DDD.Outbox;
using MartinDrozdik.DDD.Outbox.Exceptions;
using MartinDrozdik.DDD.Web.Outbox.Models;

namespace MartinDrozdik.DDD.Web.Outbox.Serialization;

/// <summary>
/// Deserializes a stored payload back into a message.
/// </summary>
/// <param name="serializerOptions">The serializer options of the outbox the payloads are read from.</param>
internal class OutboxPayloadDeserializer(JsonSerializerOptions serializerOptions)
{
    /// <summary>
    /// Reads a stored payload back into a message.
    /// </summary>
    /// <typeparam name="TMessage">The type the payload was stored as.</typeparam>
    /// <param name="payload">The stored payload.</param>
    /// <returns>The deserialized message.</returns>
    /// <exception cref="OutboxException">The payload cannot be read as <typeparamref name="TMessage"/>.</exception>
    public TMessage Deserialize<TMessage>(OutboxPayload payload)
        where TMessage : IOutboxMessage
    {
        ArgumentNullException.ThrowIfNull(payload);

        TMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<TMessage>(payload.Value, serializerOptions);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
        {
            // NotSupportedException: the type cannot be created from JSON, e.g. no constructor the serializer can pick
            // InvalidOperationException: the contract of the type is invalid, e.g. two members share a JSON name under the naming policy
            throw new OutboxException($"The stored payload of outbox message type '{TMessage.MessageType}' could not be deserialized into {typeof(TMessage).GetReadableName()}.", exception);
        }

        return message ?? throw new OutboxException($"The stored payload of outbox message type '{TMessage.MessageType}' deserialized to null.");
    }
}
