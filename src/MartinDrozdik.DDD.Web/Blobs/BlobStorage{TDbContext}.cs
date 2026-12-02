using System.Transactions;
using MartinDrozdik.DDD.Blobs;
using MartinDrozdik.DDD.Blobs.Errors;
using MartinDrozdik.DDD.Blobs.Exceptions;
using MartinDrozdik.DDD.Blobs.Models;
using MartinDrozdik.DDD.Blobs.Outbox;
using MartinDrozdik.DDD.Blobs.Stores;
using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Outbox;
using MartinDrozdik.DDD.Outbox.Exceptions;
using MartinDrozdik.DDD.Results;
using MartinDrozdik.DDD.Web.Blobs.Options;
using MartinDrozdik.DDD.Web.Outbox.Models;
using MartinDrozdik.DDD.Web.Outbox.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MartinDrozdik.DDD.Web.Blobs;

/// <summary>
/// Coordinates the blob catalogue with the content in an <see cref="IBlobStore"/>.
/// </summary>
/// <typeparam name="TDbContext">The context that owns the catalogue table.</typeparam>
/// <param name="store">The store holding the content.</param>
/// <param name="outbox">Delivers every removal of content: after a delete commits, or after an upload is not completed in time.</param>
/// <param name="containers">The registered containers; nothing is stored in any other.</param>
/// <param name="containerOptions">The configured behaviour of each container.</param>
/// <param name="deserializer">Reads back the removal an upload names, to check it removes that upload.</param>
/// <param name="timeProvider">Tells the time a blob was catalogued, and whether it has expired.</param>
/// <param name="logger">Records the drift that was tolerated.</param>
internal sealed class BlobStorage<TDbContext>(
    IBlobStore store,
    IOutbox<TDbContext> outbox,
    BlobContainerRegistry containers,
    IOptionsMonitor<BlobContainerOptions> containerOptions,
    OutboxPayloadDeserializer<TDbContext> deserializer,
    TimeProvider timeProvider,
    ILogger<BlobStorage<TDbContext>> logger) : IBlobStorage<TDbContext>
    where TDbContext : DbContext
{
    /// <inheritdoc />
    public IResult<BlobUpload, Error> PrepareUpload(TDbContext context, BlobUploadRequest request)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);

        var options = GetContainerOptions(request.Container);

        // Validate the request and its content
        // Everything the catalogue row needs is checked here, before any content is written
        if (CheckRequest(request, options) is { } refusal)
        {
            return Result.Failure<BlobUpload, Error>(refusal);
        }

        var key = BlobKey.Create(request.Container, BlobId.New());

        // Only tracked - the caller commits it, before any content is written
        // It removes the content once the grace period ends, unless AddOnSaveAsync cancels it and confirms the upload
        var cleanupSettings = new OutboxMessageSettings { AvailableAt = timeProvider.GetUtcNow() + options.OrphanGracePeriod };
        var cleanup = outbox.AddOnSave(context, DeleteBlobMessage.For(key), cleanupSettings);

        var blobUpload = new BlobUpload
        {
            Request = request,
            Key = key,
            Cleanup = cleanup,
        };
        return Result.Success<BlobUpload, Error>(blobUpload);
    }

    /// <inheritdoc />
    public async Task<IResult<Blob, Error>> AddOnSaveAsync(TDbContext context, BlobUpload upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(upload);

        var request = upload.Request;
        var key = upload.Key;

        // Validate the upload still writes into the container of its request
        // BlobUpload is a public record, so it may have been changed since PrepareUpload
        if (key.Container != request.Container)
        {
            throw new InvalidOperationException($"The upload to '{key.Path}' was prepared for container '{request.Container}'. Pass the {nameof(BlobUpload)} {nameof(PrepareUpload)} returned, unchanged.");
        }

        var options = GetContainerOptions(key.Container);

        // Validate the request again, it may have been changed since PrepareUpload
        if (CheckRequest(request, options) is { } refusal)
        {
            return Result.Failure<Blob, Error>(refusal);
        }

        // Validate a cleanup is not still pending insertion
        // Without a saved cleanup, an error / rollback would leave the content behind
        if (context.Set<OutboxMessage>().Local.FindEntry(upload.Cleanup.Id) is { State: EntityState.Added })
        {
            throw new InvalidOperationException($"The upload to '{key.Path}' is not saved yet. Save the context after {nameof(PrepareUpload)} and before {nameof(AddOnSaveAsync)}.");
        }

        // Validate the cleanup is committed, not only flushed (there is no transaction open)
        if (context.Database.CurrentTransaction is not null || Transaction.Current is not null)
        {
            throw new InvalidOperationException($"The upload to '{key.Path}' runs inside a transaction. Call {nameof(PrepareUpload)}, its save and {nameof(AddOnSaveAsync)} outside any transaction, so that save commits the removal before the content is written.");
        }

        // Validate the cleanup removes this upload
        // Cancelling the removal of another blob would leave its content behind
        await EnsureCorrectCleanupTicketAsync(context, upload.Cleanup, key, cancellationToken);

        // Find signatures for the content type, if any
        var signatures = options.ContentSignatures?.Where(s => s.MediaType == request.ContentType).ToList();

        // Write the content to the store
        // On any failure the saved cleanup removes whatever was written
        BlobWriteReceipt receipt;
        try
        {
            var writeOptions = new BlobWriteOptions(options.ComputeChecksum, options.MaxSize, signatures);
            receipt = await store.WriteAsync(key, request.Content, writeOptions, cancellationToken);
        }
        catch (BlobTooLargeException exception)
        {
            return Result.Failure<Blob, Error>(BlobErrors.TooLarge(exception.MaxSize ?? options.MaxSize ?? 0));
        }
        catch (BlobContentMismatchException exception)
        {
            // Hexadecimal for safety
            var extension = BlobName.FromFileName(request.OriginalFileName).Extension;
            BlobLogging.LogContentMismatch(logger, key.Path, request.ContentType.Value, extension, Convert.ToHexString(exception.Header.Span));
            return Result.Failure<Blob, Error>(BlobErrors.ContentMismatch(request.ContentType));
        }

        // Create the blob record
        // Done before anything is tracked, so an error leaves the cleanup message in place and the content will be removed
        var blob = Blob.Create(new CreateBlobParams
        {
            Key = key,
            OriginalFileName = string.IsNullOrWhiteSpace(request.OriginalFileName) ? BlobName.Fallback : request.OriginalFileName,
            ContentType = request.ContentType,
            Size = receipt.Size,
            CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime,
            Checksum = receipt.Checksum,
            Metadata = request.Metadata,
            CreatedBy = request.CreatedBy,
            ExpiresAtUtc = request.ExpiresAt?.UtcDateTime,
        });

        // Cancel the cleanup
        // Cancelled along insertion of the blob, so they commit or roll back together
        // Not cancellable: the content is written, and a cancelled check would not tell whether the cleanup still removes it
        if (!await outbox.RemoveOnSaveAsync(context, upload.Cleanup, CancellationToken.None))
        {
            // The grace period ran out and a processor took the cleanup, possibly before the content was written
            // Nothing will ever point at this content, so remove it right away
            await RemoveReclaimedContentAsync(key);
            BlobLogging.LogUploadReclaimed(logger, key.Path);
            throw BlobUploadReclaimedException.For(key);
        }

        // Only tracked
        // The caller's save commits the blob together with the cancelled cleanup, or rolls back both
        context.Set<Blob>().Add(blob);

        return Result.Success<Blob, Error>(blob);
    }

    /// <inheritdoc />
    public async Task<IResult<Blob, Error>> GetAsync(TDbContext context, BlobId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(id);

        var blob = await FindBlobOrDefaultAsync(context, id, cancellationToken);

        return blob is null
            ? Result.Failure<Blob, Error>(BlobErrors.NotFound(id))
            : Result.Success<Blob, Error>(blob);
    }

    /// <inheritdoc />
    public async Task<IResult<BlobContent, Error>> OpenReadAsync(TDbContext context, BlobId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(id);

        // Find the blob
        var blob = await FindBlobOrDefaultAsync(context, id, cancellationToken);
        if (blob is null)
        {
            return Result.Failure<BlobContent, Error>(BlobErrors.NotFound(id));
        }

        // Open the content
        var content = await store.OpenReadAsync(blob.Key, cancellationToken);
        if (content is null)
        {
            // Blob exists but content is missing
            BlobLogging.LogContentMissing(logger, blob.Key.Path);
            return Result.Failure<BlobContent, Error>(BlobErrors.ContentMissing(blob.Key));
        }

        return Result.Success<BlobContent, Error>(new BlobContent(blob, content));
    }

    /// <inheritdoc />
    public Task DeleteOnSaveAsync(TDbContext context, Blob blob, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(blob);

        // Both or neither is committed
        context.Set<Blob>().Remove(blob);
        outbox.AddOnSave(context, blob.ToDeleteMessage());

        return Task.CompletedTask;
    }

    /// <summary>
    /// Removes the content of an upload whose cleanup already ran.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Never cancelled: a caller who gives up (a client disconnect) must not leave the content behind.
    /// </para>
    /// <para>
    /// A failure is logged with the key and not retried.
    /// The caller gets an exception and does not save, and a context of its own would miss the state of the caller's scope (a tenant, the current user).
    /// </para>
    /// </remarks>
    /// <param name="key">The address of the content.</param>
    private async Task RemoveReclaimedContentAsync(BlobKey key)
    {
        try
        {
            await store.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception exception)
        {
            // Nothing points at the content any more, only this log does
            BlobLogging.LogReclaimedContentOrphaned(logger, exception, key.Path);
        }
    }

    /// <summary>
    /// Decides whether a request may be stored, before any of its content is written.
    /// </summary>
    /// <param name="request">What to store.</param>
    /// <param name="options">The configured behaviour of the container.</param>
    /// <returns>The reason to refuse, or null to accept.</returns>
    private static Error? CheckRequest(BlobUploadRequest request, BlobContainerOptions options)
    {
        // Validate max length of CreatedBy
        if (request.CreatedBy is { Length: > Blob.CreatedByMaxLength })
        {
            return BlobErrors.CreatedByTooLong(Blob.CreatedByMaxLength);
        }

        return CheckAllowedContent(request.ContentType, BlobName.FromFileName(request.OriginalFileName), options);
    }

    /// <summary>
    /// Decides whether content may be stored at all.
    /// </summary>
    /// <param name="contentType">The media type the content was declared as.</param>
    /// <param name="name">The name it would be catalogued under.</param>
    /// <param name="options">The configured behaviour of the container.</param>
    /// <returns>The reason to refuse, or null to accept.</returns>
    private static Error? CheckAllowedContent(MediaType contentType, BlobName name, BlobContainerOptions options)
    {
        // Validate mime type
        if (options.AllowedContentTypes is { } allowedContentTypes && !allowedContentTypes.Contains(contentType.Value))
        {
            return BlobErrors.ContentTypeNotAllowed(contentType);
        }

        // Check if the content matches any of the signatures, if any were specified
        if (options.ContentSignatures is { } signatures && !signatures.Any(s => s.MediaType == contentType))
        {
            return BlobErrors.ContentTypeNotAllowed(contentType);
        }

        // Validate extension
        if (options.AllowedExtensions is { } allowedExtensions &&
            (name.Extension is null || !allowedExtensions.Contains(name.Extension)))
        {
            return BlobErrors.ExtensionNotAllowed(name.Extension);
        }

        return null;
    }

    /// <summary>
    /// Checks that the cleanup of an upload is the removal of its own content.
    /// </summary>
    /// <remarks>
    /// A cleanup that is gone is let through: its removal already started, and <see cref="AddOnSaveAsync"/> reports the upload as reclaimed once it fails to cancel it.
    /// </remarks>
    /// <param name="context">The caller's context.</param>
    /// <param name="cleanup">The ticket the upload carries.</param>
    /// <param name="key">The address the upload writes to.</param>
    /// <param name="cancellationToken">Cancelled when the caller gives up.</param>
    /// <exception cref="InvalidOperationException">The ticket names a message that is not the <see cref="DeleteBlobMessage"/> of <paramref name="key"/>.</exception>
    private async Task EnsureCorrectCleanupTicketAsync(TDbContext context, OutboxTicket cleanup, BlobKey key, CancellationToken cancellationToken)
    {
        var message = await context.Set<OutboxMessage>()
            .AsNoTracking()
            .Where(m => m.Id == cleanup.Id)
            .Select(m => new { m.MessageType, m.Payload })
            .FirstOrDefaultAsync(cancellationToken);
        if (message is null)
        {
            return;
        }

        if (message.MessageType != DeleteBlobMessage.MessageType || !RemovesKey(message.Payload, key))
        {
            throw new InvalidOperationException($"The cleanup of the upload to '{key.Path}' is outbox message {cleanup.Id}, which does not remove that upload. Pass the {nameof(BlobUpload)} {nameof(PrepareUpload)} returned, unchanged.");
        }
    }

    /// <summary>
    /// Decides whether a stored payload is the <see cref="DeleteBlobMessage"/> of a key, read the way the outbox delivers it.
    /// </summary>
    /// <param name="payload">The stored payload.</param>
    /// <param name="key">The address the upload writes to.</param>
    /// <returns>True when the payload removes <paramref name="key"/>; false when it removes another address or is not a <see cref="DeleteBlobMessage"/> at all.</returns>
    private bool RemovesKey(OutboxPayload payload, BlobKey key)
    {
        try
        {
            return deserializer.Deserialize<DeleteBlobMessage>(payload) == DeleteBlobMessage.For(key);
        }
        catch (OutboxException)
        {
            return false;
        }
    }

    /// <summary>
    /// Finds a blob that may still be served.
    /// </summary>
    /// <remarks>
    /// An expired blob is not served even while its row waits for the sweep, the same rule <see cref="Sweepers.BlobSweeper{TDbContext}"/> applies.
    /// </remarks>
    /// <param name="context">The context holding the catalogue.</param>
    /// <param name="id">The identity to look up.</param>
    /// <param name="cancellationToken">Cancelled when the caller gives up.</param>
    /// <returns>The blob, or null when nothing is catalogued under the identity or it has expired.</returns>
    private Task<Blob?> FindBlobOrDefaultAsync(TDbContext context, BlobId id, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;

        return context.Set<Blob>().FirstOrDefaultAsync(b => b.Id == id && (b.ExpiresAt == null || b.ExpiresAt > now), cancellationToken);
    }

    /// <summary>
    /// Reads the configured behaviour of a registered container.
    /// </summary>
    /// <param name="container">The container.</param>
    /// <returns>Its options.</returns>
    /// <exception cref="InvalidOperationException">The container is not registered.</exception>
    private BlobContainerOptions GetContainerOptions(BlobContainer container)
    {
        if (!containers.Contains(container))
        {
            throw new InvalidOperationException($"Blob container '{container}' is not registered. Register it with {nameof(BlobsConfig)}.{nameof(BlobsConfig.WithContainer)}.");
        }

        return containerOptions.Get(container.Name);
    }
}
