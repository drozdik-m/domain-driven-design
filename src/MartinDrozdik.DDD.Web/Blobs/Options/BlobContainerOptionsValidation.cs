using Microsoft.Extensions.Options;

namespace MartinDrozdik.DDD.Web.Blobs.Options;

/// <summary>
/// Validates <see cref="BlobContainerOptions"/> with <see cref="BlobContainerOptionsValidator"/>.
/// </summary>
/// <remarks>
/// Runs for every named instance, so each failure names the container it belongs to.
/// </remarks>
internal sealed class BlobContainerOptionsValidation : IValidateOptions<BlobContainerOptions>
{
    private static readonly BlobContainerOptionsValidator s_validator = new();

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, BlobContainerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var result = s_validator.Validate(options);
        if (result.IsValid)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = result.Errors.Select(e => $"Failed options validation for the blob container '{name}'.{e.PropertyName} {e.ErrorCode}: {e.ErrorMessage} {e.AttemptedValue?.ToString() ?? "`null`"}");
        return ValidateOptionsResult.Fail(failures);
    }
}
