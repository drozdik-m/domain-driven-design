using MartinDrozdik.DDD.Web.Outbox.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MartinDrozdik.DDD.Web.Outbox.Serialization;

/// <summary>
/// Reads the stored payloads of the outbox over <typeparamref name="TDbContext"/> with its <see cref="OutboxOptions{TDbContext}.SerializerOptions"/>.
/// </summary>
/// <typeparam name="TDbContext">The context that owns the outbox.</typeparam>
/// <param name="options">The options of that outbox.</param>
internal sealed class OutboxPayloadDeserializer<TDbContext>(IOptions<OutboxOptions<TDbContext>> options)
    : OutboxPayloadDeserializer(options.Value.SerializerOptions)
    where TDbContext : DbContext
{
}
