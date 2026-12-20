using MartinDrozdik.DDD.Extensions;
using Microsoft.Extensions.Options;

namespace MartinDrozdik.DDD.Web.RecurringTasks.Options;

/// <summary>
/// Validates <see cref="RecurringTaskOptions{TTask}"/> with <see cref="RecurringTaskOptionsValidator{TTask}"/>.
/// </summary>
/// <typeparam name="TTask">The task whose schedule is validated.</typeparam>
internal sealed class RecurringTaskOptionsValidation<TTask> : IValidateOptions<RecurringTaskOptions<TTask>>
    where TTask : IRecurringTask
{
    private static readonly RecurringTaskOptionsValidator<TTask> s_validator = new();
    private static readonly string s_taskName = typeof(TTask).GetReadableName();

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, RecurringTaskOptions<TTask> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var result = s_validator.Validate(options);
        if (result.IsValid)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = result.Errors.Select(e => $"Failed options validation for recurring task {s_taskName}.{e.PropertyName} {e.ErrorCode}: {e.ErrorMessage} {e.AttemptedValue?.ToString() ?? "`null`"}");
        return ValidateOptionsResult.Fail(failures);
    }
}
