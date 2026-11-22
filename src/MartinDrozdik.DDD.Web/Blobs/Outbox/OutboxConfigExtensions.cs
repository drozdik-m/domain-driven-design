using MartinDrozdik.DDD.Blobs.Outbox;
using MartinDrozdik.DDD.Blobs.Stores;
using MartinDrozdik.DDD.Web.Outbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace MartinDrozdik.DDD.Web.Blobs.Outbox;

/// <summary>
/// Extensions for <see cref="OutboxConfig"/>.
/// </summary>
public static class OutboxConfigExtensions
{
    /// <summary>
    /// Registers the message type blob storage delivers through the outbox.
    /// </summary>
    /// <remarks>
    /// Needs <see cref="IBlobStore"/>. Without a store the application fails at startup.
    /// </remarks>
    /// <param name="config">The <see cref="OutboxConfig"/> to extend.</param>
    /// <returns>The <see cref="OutboxConfig"/> for chaining.</returns>
    /// <example>
    /// <code>
    /// builder.AddOutbox&lt;InvoiceDbContext&gt;(config =&gt; config
    ///     .WithMessage&lt;InvoiceDraftedMessage, InvoiceDraftedMessageHandler&gt;()
    ///     .WithBlobs());
    /// </code>
    /// </example>
    public static OutboxConfig WithBlobs(this OutboxConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        config.Services.AddOptions<BlobOutboxOptions>().ValidateOnStart();
        config.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<BlobOutboxOptions>, BlobOutboxOptionsValidation>());

        return config.WithMessage<DeleteBlobMessage, DeleteBlobMessageHandler>();
    }
}
