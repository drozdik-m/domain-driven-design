using MartinDrozdik.DDD.Extensions;
using Microsoft.Extensions.Options;

namespace MartinDrozdik.DDD.Options;

/// <summary>
/// Verifies <see cref="IValidatedAppOptions{TOptions}"/> with their own <see cref="IValidatedAppOptions{TOptions}.Validator"/>.
/// </summary>
/// <typeparam name="TOptions">The type of the option to validate.</typeparam>
public class FluentValidateOptions<TOptions> : IValidateOptions<TOptions>
    where TOptions : class, IValidatedAppOptions<TOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, TOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Do the validation
        var validator = TOptions.Validator;
        var result = validator.Validate(options);

        // Check results
        if (result.IsValid)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = result.Errors.Select(e => $"Failed options validation for {options.GetType().GetReadableName()}.{e.PropertyName} {e.ErrorCode}: {e.ErrorMessage} {e.AttemptedValue?.ToString() ?? "`null`"}");
        return ValidateOptionsResult.Fail(failures);
    }
}
