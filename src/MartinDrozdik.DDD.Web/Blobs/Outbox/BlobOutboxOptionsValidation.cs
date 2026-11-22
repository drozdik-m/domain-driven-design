using MartinDrozdik.DDD.Blobs.Outbox;
using MartinDrozdik.DDD.Blobs.Stores;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MartinDrozdik.DDD.Web.Blobs.Outbox;

/// <summary>
/// Validates that an application delivering <see cref="DeleteBlobMessage"/> has an <see cref="IBlobStore"/> to remove the content from.
/// </summary>
/// <remarks>
/// Without the check, a worker that has the outbox but no store would fail every delivery, retry it and dead-letter it, and the content would never be removed.
/// </remarks>
/// <param name="services">Tells whether a service is registered, without resolving it.</param>
internal sealed class BlobOutboxOptionsValidation(IServiceProviderIsService services) : IValidateOptions<BlobOutboxOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, BlobOutboxOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return services.IsService(typeof(IBlobStore))
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"The outbox delivers {nameof(DeleteBlobMessage)} ({nameof(OutboxConfigExtensions.WithBlobs)}()), but no {nameof(IBlobStore)} is registered to remove the content from. Add {nameof(HostApplicationBuilderExtensions.AddFileBlobStore)}, or your own {nameof(IBlobStore)}, to every application that runs this outbox, including a worker that only delivers it.");
    }
}
