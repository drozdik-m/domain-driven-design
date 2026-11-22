using MartinDrozdik.DDD.Blobs.Signatures;
using MartinDrozdik.DDD.Blobs.Stores;

namespace MartinDrozdik.DDD.Blobs.Exceptions;

/// <summary>
/// Reports that content did not start with any of the signatures it had to match.
/// </summary>
/// <remarks>
/// Thrown by <see cref="BlobContentCopier"/> before anything is written.
/// </remarks>
public class BlobContentMismatchException : BlobException
{
    /// <summary>
    /// The most bytes kept in <see cref="Header"/>.
    /// </summary>
    public const int HeaderLength = 30;

    /// <summary>
    /// Initializes a new instance of the <see cref="BlobContentMismatchException"/> class.
    /// </summary>
    public BlobContentMismatchException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BlobContentMismatchException"/> class.
    /// </summary>
    /// <param name="message">The exception message.</param>
    public BlobContentMismatchException(string? message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BlobContentMismatchException"/> class.
    /// </summary>
    /// <param name="message">The exception message.</param>
    /// <param name="innerException">Inner exception if any.</param>
    public BlobContentMismatchException(string? message, Exception? innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Gets the first bytes of the refused content, at most <see cref="HeaderLength"/> of them, to log a mistake or an attack.
    /// </summary>
    /// <remarks>
    /// Kept out of <see cref="Exception.Message"/>, which may reach the client. Log them as hexadecimal, never as text.
    /// </remarks>
    public ReadOnlyMemory<byte> Header { get; private init; }

    /// <summary>
    /// Initializes a new instance of the <see cref="BlobContentMismatchException"/> class.
    /// </summary>
    /// <param name="signatures">The signatures the content had to match, one of them at least.</param>
    /// <returns>The exception.</returns>
    public static BlobContentMismatchException ForSignatures(IEnumerable<ContentSignature> signatures)
        => ForSignatures(signatures, []);

    /// <summary>
    /// Initializes a new instance of the <see cref="BlobContentMismatchException"/> class.
    /// </summary>
    /// <param name="signatures">The signatures the content had to match, one of them at least.</param>
    /// <param name="content">The start of the refused content; the first <see cref="HeaderLength"/> bytes are copied into <see cref="Header"/>.</param>
    /// <returns>The exception.</returns>
    public static BlobContentMismatchException ForSignatures(IEnumerable<ContentSignature> signatures, ReadOnlySpan<byte> content)
    {
        ArgumentNullException.ThrowIfNull(signatures);

        var expected = string.Join(", ", signatures.Select(s => $"'{s}'"));
        var message = expected.Length == 0
            ? "The content was refused, because no signature was allowed."
            : $"The content does not start with any of {expected}.";

        return new(message) { Header = content[..Math.Min(content.Length, HeaderLength)].ToArray() };
    }
}
