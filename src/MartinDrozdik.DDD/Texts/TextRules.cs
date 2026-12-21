using System.Collections.Immutable;
using System.Text.RegularExpressions;
using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Errors.WellKnown;
using MartinDrozdik.DDD.Exceptions;
using MartinDrozdik.DDD.Extensions;
using MartinDrozdik.DDD.Results;

namespace MartinDrozdik.DDD.Texts;

/// <summary>
/// The immutable rules a text must follow.
/// </summary>
/// <remarks>
/// <para>
/// The first failed check stops the rest and becomes an <see cref="Error"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// TextRules.For(nameof(Project.Description))
///     .Trim()
///     .NotEmpty()
///     .MaxLength(2000)
///     .WithCode(ProjectErrorCodes.DescriptionTooLong)
///     .WithMessage("A description may be at most 2000 characters long.");
/// </code>
/// </example>
public sealed class TextRules
{
    private readonly ImmutableArray<ITextStep> _steps;

    /// <summary>
    /// Initializes a new instance of the <see cref="TextRules"/> class.
    /// </summary>
    /// <param name="property">The key of the error detail.</param>
    /// <param name="steps">The normalizations and checks, in order.</param>
    private TextRules(string property, ImmutableArray<ITextStep> steps)
    {
        Property = property;
        _steps = steps;
    }

    /// <summary>
    /// One step of the rules.
    /// </summary>
    private interface ITextStep;

    /// <summary>
    /// Gets the name of the property the text is meant for.
    /// Key for <see cref="ErrorDetail"/>.
    /// </summary>
    public string Property { get; }

    /// <summary>
    /// Starts empty rules for a property.
    /// </summary>
    /// <param name="property">The name of the property the text is meant for, such as <c>nameof(Project.Description)</c>.</param>
    /// <returns>Rules that accept any text.</returns>
    public static TextRules For(string property)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(property);
        return new TextRules(property, []);
    }

    /// <summary>
    /// Copies the rules for another property.
    /// </summary>
    /// <param name="property">The name of the property the text is meant for.</param>
    /// <returns>The same rules reporting errors under <paramref name="property"/>.</returns>
    public TextRules WithProperty(string property)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(property);
        return new TextRules(property, _steps);
    }

    /// <summary>
    /// Removes leading and trailing white space.
    /// </summary>
    /// <returns>The rules with the normalization added.</returns>
    public TextRules Trim() => AddNormalization(static value => value.Trim());

    /// <summary>
    /// Converts the text to lowercase using the casing rules of the invariant culture.
    /// </summary>
    /// <returns>The rules with the normalization added.</returns>
    public TextRules ToLowerInvariant() => AddNormalization(static value => value.ToLowerInvariant());

    /// <summary>
    /// Converts the text to uppercase using the casing rules of the invariant culture.
    /// </summary>
    /// <returns>The rules with the normalization added.</returns>
    public TextRules ToUpperInvariant() => AddNormalization(static value => value.ToUpperInvariant());

    /// <summary>
    /// Shortens a text longer than <paramref name="maxLength"/> characters, counted as <see cref="string.Length"/>, instead of refusing it.
    /// </summary>
    /// <remarks>
    /// Uses <see cref="StringExtensions.Truncate(string, int)"/>, so it never cuts a character in half and the result may be a little shorter than <paramref name="maxLength"/>.
    /// Add it after <see cref="Trim"/>, so trailing white space does not take up the limit.
    /// </remarks>
    /// <param name="maxLength">The most characters to keep.</param>
    /// <returns>The rules with the normalization added.</returns>
    public TextRules Truncate(int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);
        return AddNormalization(value => value.Truncate(maxLength));
    }

    /// <summary>
    /// Changes the text with a custom normalization.
    /// </summary>
    /// <param name="normalization">Takes the text and returns its normalized form. Must not return null.</param>
    /// <returns>The rules with the normalization added.</returns>
    public TextRules Normalize(Func<string, string> normalization)
    {
        ArgumentNullException.ThrowIfNull(normalization);
        return AddNormalization(normalization);
    }

    /// <summary>
    /// Refuses a text that is empty or only white space. A null text counts as empty.
    /// </summary>
    /// <returns>The rules with the check added.</returns>
    public TextRules NotEmpty()
        => AddCheck(
            static value => !string.IsNullOrWhiteSpace(value),
            static (property, _) => $"'{property}' must not be empty.");

    /// <summary>
    /// Refuses a text shorter than <paramref name="minLength"/> characters, counted as <see cref="string.Length"/>.
    /// </summary>
    /// <param name="minLength">The fewest characters allowed.</param>
    /// <returns>The rules with the check added.</returns>
    public TextRules MinLength(int minLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minLength);
        return AddCheck(
            value => value.Length >= minLength,
            (property, value) => $"'{property}' must be at least {minLength} characters long, but it is {value.Length}.");
    }

    /// <summary>
    /// Refuses a text longer than <paramref name="maxLength"/> characters, counted as <see cref="string.Length"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="string.Length"/> counts UTF-16 code units, the same unit as the length of an <c>nvarchar</c> column.
    /// </remarks>
    /// <param name="maxLength">The most characters allowed.</param>
    /// <returns>The rules with the check added.</returns>
    public TextRules MaxLength(int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);
        return AddCheck(
            value => value.Length <= maxLength,
            (property, value) => $"'{property}' must be at most {maxLength} characters long, but it is {value.Length}.");
    }

    /// <summary>
    /// Refuses a text that does not follow a <see cref="TextFormat"/>.
    /// </summary>
    /// <param name="format">The format the text must follow.</param>
    /// <returns>The rules with the check added.</returns>
    public TextRules Format(TextFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return AddCheck(
            format.IsSatisfiedBy,
            (property, _) => $"'{property}' must be written in {format}, such as '{format.Example}'.");
    }

    /// <summary>
    /// Refuses a text that does not match a regular expression.
    /// </summary>
    /// <remarks>
    /// The expression decides on its own whether it must match the whole text: anchor it with <c>^</c> and <c>\z</c> for that.
    /// The default message does not describe the pattern, so give one with <see cref="WithMessage(string)"/>.
    /// </remarks>
    /// <param name="regex">The expression the text must match.</param>
    /// <returns>The rules with the check added.</returns>
    public TextRules Matches(Regex regex)
    {
        ArgumentNullException.ThrowIfNull(regex);
        return AddCheck(
            regex.IsMatch,
            static (property, _) => $"'{property}' is not in the expected format.");
    }

    /// <summary>
    /// Refuses a text that a custom predicate rejects.
    /// </summary>
    /// <param name="predicate">Takes the text and returns true when it is valid.</param>
    /// <param name="message">The message of the error when the predicate returns false.</param>
    /// <returns>The rules with the check added.</returns>
    public TextRules Must(Func<string, bool> predicate, string message)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return AddCheck(predicate, (_, _) => message);
    }

    /// <summary>
    /// Sets the error code of the check added last, in place of <see cref="ErrorCodes.InvalidObject"/>.
    /// </summary>
    /// <param name="code">The code of the error the check reports.</param>
    /// <returns>The rules with the check changed.</returns>
    /// <exception cref="InvalidOperationException">The last thing added is not a check.</exception>
    public TextRules WithCode(ErrorCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return ChangeLastCheck(check => check with { Code = code }, nameof(WithCode));
    }

    /// <summary>
    /// Sets the message of the check added last.
    /// It becomes both the <see cref="Error.Message"/> and the value of the <see cref="ErrorDetail"/>.
    /// </summary>
    /// <param name="message">The message of the error the check reports.</param>
    /// <returns>The rules with the check changed.</returns>
    /// <exception cref="InvalidOperationException">The last thing added is not a check.</exception>
    public TextRules WithMessage(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return ChangeLastCheck(check => check with { Message = _ => message }, nameof(WithMessage));
    }

    /// <summary>
    /// Sets the message of the check added last, built from the refused text.
    /// It becomes both the <see cref="Error.Message"/> and the value of the <see cref="ErrorDetail"/>.
    /// </summary>
    /// <param name="message">Takes the refused text, after the normalizations before the check, and returns the message.</param>
    /// <returns>The rules with the check changed.</returns>
    /// <exception cref="InvalidOperationException">The last thing added is not a check.</exception>
    public TextRules WithMessage(Func<string, string> message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return ChangeLastCheck(check => check with { Message = message }, nameof(WithMessage));
    }

    /// <summary>
    /// Runs the normalizations and checks over a text, in the order they were added.
    /// </summary>
    /// <param name="value">The text to apply the rules to. A null text counts as empty.</param>
    /// <returns>The normalized text, or the <see cref="Error"/> of the first failed check.</returns>
    /// <exception cref="InvalidOperationException">A normalization returned null.</exception>
    public Result<string, Error> Apply(string? value)
    {
        var text = value ?? string.Empty;
        foreach (var step in _steps)
        {
            switch (step)
            {
                case Normalization normalization:
                    text = normalization.Normalize(text)
                        ?? throw new InvalidOperationException($"A normalization of the rules for '{Property}' returned null.");
                    break;

                case Check check when !check.IsValid(text):
                    return ToError(check, text);
            }
        }

        return text;
    }

    /// <summary>
    /// Runs the normalizations and checks over a text and throws when a check fails.
    /// </summary>
    /// <param name="value">The text to apply the rules to. A null text counts as empty.</param>
    /// <returns>The normalized text.</returns>
    /// <exception cref="BusinessRuleValidationException">A check failed. Carries the <see cref="Error"/> <see cref="Apply(string?)"/> returns.</exception>
    /// <exception cref="InvalidOperationException">A normalization returned null.</exception>
    public string ApplyOrThrow(string? value)
    {
        var result = Apply(value);
        if (result.TryGetError(out var error))
        {
            throw error.ToValidationException();
        }

        return result.Value;
    }

    /// <summary>
    /// Builds the error a failed check reports.
    /// </summary>
    /// <param name="check">The check that failed.</param>
    /// <param name="text">The text the check refused.</param>
    /// <returns>The <see cref="Error"/>.</returns>
    private Error ToError(Check check, string text)
    {
        var message = check.Message?.Invoke(text) ?? check.DefaultMessage(Property, text);
        return new ErrorBuilder()
            .WithCode(check.Code ?? ErrorCodes.InvalidObject)
            .WithMessage(message)
            .WithDetail(Property, message)
            .Build();
    }

    private TextRules AddNormalization(Func<string, string> normalize)
        => new(Property, _steps.Add(new Normalization(normalize)));

    private TextRules AddCheck(Func<string, bool> isValid, Func<string, string, string> defaultMessage)
        => new(Property, _steps.Add(new Check(isValid, defaultMessage)));

    private TextRules ChangeLastCheck(Func<Check, Check> change, string method)
    {
        if (_steps.IsEmpty || _steps[^1] is not Check check)
        {
            throw new InvalidOperationException($"{method}() changes the check added right before it, such as {nameof(MaxLength)}(), but the rules for '{Property}' do not end with a check.");
        }

        return new TextRules(Property, _steps.SetItem(_steps.Length - 1, change(check)));
    }

    /// <summary>
    /// A step that changes the text.
    /// </summary>
    /// <param name="Normalize">Takes the text and returns its normalized form.</param>
    private sealed record Normalization(Func<string, string> Normalize) : ITextStep;

    /// <summary>
    /// A step that may refuse the text.
    /// </summary>
    /// <param name="IsValid">Takes the text and returns true when it passes.</param>
    /// <param name="DefaultMessage">Takes the property and the text and returns the message used when <see cref="Message"/> is null.</param>
    private sealed record Check(Func<string, bool> IsValid, Func<string, string, string> DefaultMessage) : ITextStep
    {
        /// <summary>
        /// Gets the code of the error, or null for <see cref="ErrorCodes.InvalidObject"/>.
        /// </summary>
        public ErrorCode? Code { get; init; }

        /// <summary>
        /// Gets the custom message built from the text, or null for <see cref="DefaultMessage"/>.
        /// </summary>
        public Func<string, string>? Message { get; init; }
    }
}
