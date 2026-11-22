namespace MartinDrozdik.DDD.Web.Blobs.Outbox;

/// <summary>
/// Marks an application whose outbox delivers the blob messages.
/// </summary>
/// <remarks>
/// It has no settings. It exists so that <see cref="BlobOutboxOptionsValidation"/> runs at startup.
/// </remarks>
#pragma warning disable S2094 // Classes should not be empty
internal sealed class BlobOutboxOptions
{
}
#pragma warning restore S2094 // Classes should not be empty
