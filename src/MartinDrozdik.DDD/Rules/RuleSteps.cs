using System.Collections.Immutable;
using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Errors.WellKnown;
using MartinDrozdik.DDD.Numbers;
using MartinDrozdik.DDD.Results;
using MartinDrozdik.DDD.Texts;

namespace MartinDrozdik.DDD.Rules;

/// <summary>
/// The immutable list of normalizations and checks behind <see cref="TextRules"/> and <see cref="NumberRules{TNumber}"/>.
/// </summary>
/// <typeparam name="T">The type of the value the steps run over.</typeparam>
internal sealed class RuleSteps<T>
    where T : notnull
{
    private readonly ImmutableArray<IStep> _steps;

    /// <summary>
    /// Initializes a new instance of the <see cref="RuleSteps{T}"/> class without any steps.
    /// </summary>
    /// <param name="property">The key of the error detail.</param>
    public RuleSteps(string property)
        : this(property, [])
    {
    }

    private RuleSteps(string property, ImmutableArray<IStep> steps)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(property);
        Property = property;
        _steps = steps;
    }

    /// <summary>
    /// One step of the rules.
    /// </summary>
    private interface IStep;

    /// <summary>
    /// Gets the key of the error detail.
    /// </summary>
    public string Property { get; }

    /// <summary>
    /// Builds the error of a refused value.
    /// </summary>
    /// <param name="property">The key of the error detail.</param>
    /// <param name="code">The code of the error.</param>
    /// <param name="message">The message of the error and of its detail.</param>
    /// <returns>The <see cref="Error"/>.</returns>
    public static Error ToError(string property, ErrorCode code, string message)
        => new ErrorBuilder()
            .WithCode(code)
            .WithMessage(message)
            .WithDetail(property, message)
            .Build();

    /// <summary>
    /// Copies the steps for another property.
    /// </summary>
    /// <param name="property">The key of the error detail.</param>
    /// <returns>The same steps reporting errors under <paramref name="property"/>.</returns>
    public RuleSteps<T> WithProperty(string property) => new(property, _steps);

    /// <summary>
    /// Adds a step that changes the value.
    /// </summary>
    /// <param name="normalize">Takes the value and returns its normalized form.</param>
    /// <returns>The steps with the normalization added.</returns>
    public RuleSteps<T> AddNormalization(Func<T, T> normalize)
    {
        ArgumentNullException.ThrowIfNull(normalize);
        return new RuleSteps<T>(Property, _steps.Add(new Normalization(normalize)));
    }

    /// <summary>
    /// Adds a step that may refuse the value.
    /// </summary>
    /// <param name="isValid">Takes the value and returns true when it passes.</param>
    /// <param name="defaultMessage">Takes the property and the value and returns the message used when <see cref="WithMessage"/> sets none.</param>
    /// <returns>The steps with the check added.</returns>
    public RuleSteps<T> AddCheck(Func<T, bool> isValid, Func<string, T, string> defaultMessage)
    {
        ArgumentNullException.ThrowIfNull(isValid);
        return new RuleSteps<T>(Property, _steps.Add(new Check(isValid, defaultMessage)));
    }

    /// <summary>
    /// Sets the error code of the check added last.
    /// </summary>
    /// <param name="code">The code of the error the check reports.</param>
    /// <returns>The steps with the check changed.</returns>
    /// <exception cref="InvalidOperationException">The last step is not a check.</exception>
    public RuleSteps<T> WithCode(ErrorCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return ChangeLastCheck(check => check with { Code = code }, nameof(WithCode));
    }

    /// <summary>
    /// Sets the message of the check added last.
    /// </summary>
    /// <param name="message">Takes the refused value and returns the message.</param>
    /// <returns>The steps with the check changed.</returns>
    /// <exception cref="InvalidOperationException">The last step is not a check.</exception>
    public RuleSteps<T> WithMessage(Func<T, string> message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return ChangeLastCheck(check => check with { Message = message }, nameof(WithMessage));
    }

    /// <summary>
    /// Runs the steps over a value, in the order they were added.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The normalized value, or the <see cref="Error"/> of the first failed check.</returns>
    /// <exception cref="InvalidOperationException">A normalization returned null.</exception>
    public Result<T, Error> Apply(T value)
    {
        foreach (var step in _steps)
        {
            switch (step)
            {
                case Normalization normalization:
                    value = normalization.Normalize(value)
                        ?? throw new InvalidOperationException($"A normalization of the rules for '{Property}' returned null.");
                    break;

                case Check check when !check.IsValid(value):
                    return ToError(
                        Property,
                        check.Code ?? ErrorCodes.InvalidObject,
                        check.Message?.Invoke(value) ?? check.DefaultMessage(Property, value));
            }
        }

        return value;
    }

    private RuleSteps<T> ChangeLastCheck(Func<Check, Check> change, string method)
    {
        if (_steps.IsEmpty || _steps[^1] is not Check check)
        {
            throw new InvalidOperationException($"{method}() changes the check added right before it, but the rules for '{Property}' do not end with a check.");
        }

        return new RuleSteps<T>(Property, _steps.SetItem(_steps.Length - 1, change(check)));
    }

    /// <summary>
    /// A step that changes the value.
    /// </summary>
    /// <param name="Normalize">Takes the value and returns its normalized form.</param>
    private sealed record Normalization(Func<T, T> Normalize) : IStep;

    /// <summary>
    /// A step that may refuse the value.
    /// </summary>
    /// <param name="IsValid">Takes the value and returns true when it passes.</param>
    /// <param name="DefaultMessage">Takes the property and the value and returns the message used when <see cref="Message"/> is null.</param>
    private sealed record Check(Func<T, bool> IsValid, Func<string, T, string> DefaultMessage) : IStep
    {
        /// <summary>
        /// Gets the code of the error, or null for <see cref="ErrorCodes.InvalidObject"/>.
        /// </summary>
        public ErrorCode? Code { get; init; }

        /// <summary>
        /// Gets the custom message built from the value, or null for <see cref="DefaultMessage"/>.
        /// </summary>
        public Func<T, string>? Message { get; init; }
    }
}
