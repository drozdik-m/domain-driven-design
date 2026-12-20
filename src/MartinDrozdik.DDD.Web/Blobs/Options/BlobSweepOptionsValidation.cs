using Microsoft.Extensions.Options;

namespace MartinDrozdik.DDD.Web.Blobs.Options;

/// <summary>
/// Validates <see cref="BlobSweepOptions"/> with <see cref="BlobSweepOptionsValidator"/>.
/// </summary>
internal sealed class BlobSweepOptionsValidation : IValidateOptions<BlobSweepOptions>
{
    private static readonly BlobSweepOptionsValidator s_validator = new();

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, BlobSweepOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var result = s_validator.Validate(options);
        if (result.IsValid)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = result.Errors.Select(e => $"Failed options validation for the blob sweep.{e.PropertyName} {e.ErrorCode}: {e.ErrorMessage} {e.AttemptedValue?.ToString() ?? "`null`"}");
        return ValidateOptionsResult.Fail(failures);
    }
}
