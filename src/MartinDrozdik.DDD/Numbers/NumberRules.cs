using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Errors.WellKnown;
using MartinDrozdik.DDD.Exceptions;
using MartinDrozdik.DDD.Extensions;
using MartinDrozdik.DDD.Results;
using MartinDrozdik.DDD.Rules;

namespace MartinDrozdik.DDD.Numbers;

/// <summary>
/// The immutable rules a number must follow.
/// </summary>
/// <remarks>
/// <para>
/// The first failed check stops the rest and becomes an <see cref="Error"/>.
/// </para>
/// <para>
/// The rules refuse NaN even when they hold no checks. They accept an infinity unless a check, such as <see cref="Max(TNumber)"/>, refuses it.
/// </para>
/// <para>
/// <see cref="NumberRulesExtensions"/> adds the rules for decimal places, which only types such as <see cref="decimal"/> and <see cref="double"/> have.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// NumberRules&lt;decimal&gt;.For(nameof(Product.Price))
///     .Round(2, MidpointRounding.AwayFromZero)
///     .Positive()
///     .Max(1_000_000)
///     .WithCode(ProductErrorCodes.PriceTooHigh)
///     .WithMessage("A price may be at most 1000000.");
/// </code>
/// </example>
/// <typeparam name="TNumber">The type of the number, such as <see cref="int"/> or <see cref="decimal"/>.</typeparam>
public sealed class NumberRules<TNumber>
    where TNumber : struct, INumber<TNumber>
{
    private readonly RuleSteps<TNumber> _steps;

    /// <summary>
    /// Initializes a new instance of the <see cref="NumberRules{TNumber}"/> class.
    /// </summary>
    /// <param name="steps">The normalizations and checks, in order.</param>
    private NumberRules(RuleSteps<TNumber> steps)
    {
        _steps = steps;
    }

    /// <summary>
    /// Gets the name of the property the number is meant for.
    /// Key for <see cref="ErrorDetail"/>.
    /// </summary>
    public string Property => _steps.Property;

#pragma warning disable S2743, CA1000 // Static member in a generic type - the caller names the number type here
    /// <summary>
    /// Starts empty rules for a property.
    /// </summary>
    /// <param name="property">The name of the property the number is meant for, such as <c>nameof(Product.Price)</c>.</param>
    /// <returns>Rules that accept any number.</returns>
    public static NumberRules<TNumber> For(string property) => new(new RuleSteps<TNumber>(property));
#pragma warning restore S2743, CA1000

    /// <summary>
    /// Copies the rules for another property.
    /// </summary>
    /// <param name="property">The name of the property the number is meant for.</param>
    /// <returns>The same rules reporting errors under <paramref name="property"/>.</returns>
    public NumberRules<TNumber> WithProperty(string property) => new(_steps.WithProperty(property));

    /// <summary>
    /// Moves a number outside the range to its nearest end instead of refusing it.
    /// </summary>
    /// <param name="min">The lowest number to keep.</param>
    /// <param name="max">The highest number to keep.</param>
    /// <returns>The rules with the normalization added.</returns>
    public NumberRules<TNumber> Clamp(TNumber min, TNumber max)
    {
        ThrowIfInvalidRange(min, max);
        return Normalize(value => TNumber.Clamp(value, min, max));
    }

    /// <summary>
    /// Changes the number with a custom normalization.
    /// </summary>
    /// <param name="normalization">Takes the number and returns its normalized form.</param>
    /// <returns>The rules with the normalization added.</returns>
    public NumberRules<TNumber> Normalize(Func<TNumber, TNumber> normalization) => new(_steps.AddNormalization(normalization));

    /// <summary>
    /// Refuses a number lower than <paramref name="min"/>.
    /// </summary>
    /// <param name="min">The lowest number allowed.</param>
    /// <returns>The rules with the check added.</returns>
    public NumberRules<TNumber> Min(TNumber min)
    {
        ThrowIfNaN(min);
        return AddCheck(value => value >= min, property => string.Create(CultureInfo.InvariantCulture, $"'{property}' must be at least {min}."));
    }

    /// <summary>
    /// Refuses a number higher than <paramref name="max"/>.
    /// </summary>
    /// <param name="max">The highest number allowed.</param>
    /// <returns>The rules with the check added.</returns>
    public NumberRules<TNumber> Max(TNumber max)
    {
        ThrowIfNaN(max);
        return AddCheck(value => value <= max, property => string.Create(CultureInfo.InvariantCulture, $"'{property}' must be at most {max}."));
    }

    /// <summary>
    /// Refuses a number outside a range. Both ends belong to the range.
    /// </summary>
    /// <param name="min">The lowest number allowed.</param>
    /// <param name="max">The highest number allowed.</param>
    /// <returns>The rules with the check added.</returns>
    public NumberRules<TNumber> Between(TNumber min, TNumber max)
    {
        ThrowIfInvalidRange(min, max);
        return AddCheck(value => value >= min && value <= max, property => string.Create(CultureInfo.InvariantCulture, $"'{property}' must be between {min} and {max}."));
    }

    /// <summary>
    /// Refuses a number lower than or equal to <paramref name="limit"/>.
    /// </summary>
    /// <param name="limit">The number the value must exceed.</param>
    /// <returns>The rules with the check added.</returns>
    public NumberRules<TNumber> GreaterThan(TNumber limit)
    {
        ThrowIfNaN(limit);
        return AddCheck(value => value > limit, property => string.Create(CultureInfo.InvariantCulture, $"'{property}' must be greater than {limit}."));
    }

    /// <summary>
    /// Refuses a number higher than or equal to <paramref name="limit"/>.
    /// </summary>
    /// <param name="limit">The number the value must stay below.</param>
    /// <returns>The rules with the check added.</returns>
    public NumberRules<TNumber> LessThan(TNumber limit)
    {
        ThrowIfNaN(limit);
        return AddCheck(value => value < limit, property => string.Create(CultureInfo.InvariantCulture, $"'{property}' must be less than {limit}."));
    }

    /// <summary>
    /// Refuses zero and negative numbers.
    /// </summary>
    /// <returns>The rules with the check added.</returns>
    public NumberRules<TNumber> Positive() => GreaterThan(TNumber.Zero);

    /// <summary>
    /// Refuses negative numbers.
    /// </summary>
    /// <returns>The rules with the check added.</returns>
    public NumberRules<TNumber> NotNegative()
        => AddCheck(static value => value >= TNumber.Zero, static property => $"'{property}' must not be negative.");

    /// <summary>
    /// Refuses zero.
    /// </summary>
    /// <returns>The rules with the check added.</returns>
    public NumberRules<TNumber> NotZero()
        => AddCheck(static value => value != TNumber.Zero, static property => $"'{property}' must not be zero.");

    /// <summary>
    /// Refuses a number that a custom predicate rejects.
    /// </summary>
    /// <param name="predicate">Takes the number and returns true when it is valid.</param>
    /// <param name="message">The message of the error when the predicate returns false.</param>
    /// <returns>The rules with the check added.</returns>
    public NumberRules<TNumber> Must(Func<TNumber, bool> predicate, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return AddCheck(predicate, _ => message);
    }

    /// <summary>
    /// Sets the error code of the check added last, in place of <see cref="ErrorCodes.InvalidObject"/>.
    /// </summary>
    /// <param name="code">The code of the error the check reports.</param>
    /// <returns>The rules with the check changed.</returns>
    /// <exception cref="InvalidOperationException">The last thing added is not a check.</exception>
    public NumberRules<TNumber> WithCode(ErrorCode code) => new(_steps.WithCode(code));

    /// <summary>
    /// Sets the message of the check added last.
    /// It becomes both the <see cref="Error.Message"/> and the value of the <see cref="ErrorDetail"/>.
    /// </summary>
    /// <param name="message">The message of the error the check reports.</param>
    /// <returns>The rules with the check changed.</returns>
    /// <exception cref="InvalidOperationException">The last thing added is not a check.</exception>
    public NumberRules<TNumber> WithMessage(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return WithMessage(_ => message);
    }

    /// <summary>
    /// Sets the message of the check added last, built from the refused number.
    /// It becomes both the <see cref="Error.Message"/> and the value of the <see cref="ErrorDetail"/>.
    /// </summary>
    /// <param name="message">Takes the refused number, after the normalizations before the check, and returns the message.</param>
    /// <returns>The rules with the check changed.</returns>
    /// <exception cref="InvalidOperationException">The last thing added is not a check.</exception>
    public NumberRules<TNumber> WithMessage(Func<TNumber, string> message) => new(_steps.WithMessage(message));

    /// <summary>
    /// Runs the normalizations and checks over a number, in the order they were added.
    /// </summary>
    /// <param name="value">The number to apply the rules to.</param>
    /// <returns>The normalized number, or the <see cref="Error"/> of the first failed check. NaN is an <see cref="ErrorCodes.InvalidObject"/> error.</returns>
    public Result<TNumber, Error> Apply(TNumber value)
    {
        if (TNumber.IsNaN(value))
        {
            return NaNError();
        }

        // A custom normalization may produce NaN too, for example by dividing zero by zero
        var result = _steps.Apply(value);
        return result.TryGetValue(out var number) && TNumber.IsNaN(number) ? NaNError() : result;
    }

    /// <summary>
    /// Runs the normalizations and checks over a number and throws when a check fails.
    /// </summary>
    /// <param name="value">The number to apply the rules to.</param>
    /// <returns>The normalized number.</returns>
    /// <exception cref="BusinessRuleValidationException">A check failed. Carries the <see cref="Error"/> <see cref="Apply(TNumber)"/> returns.</exception>
    public TNumber ApplyOrThrow(TNumber value)
    {
        var result = Apply(value);
        if (result.TryGetError(out var error))
        {
            throw error.ToValidationException();
        }

        return result.Value;
    }

    /// <summary>
    /// Adds a check whose default message does not contain the refused number.
    /// </summary>
    /// <param name="isValid">Takes the number and returns true when it passes.</param>
    /// <param name="defaultMessage">Takes the property and returns the message.</param>
    /// <returns>The rules with the check added.</returns>
    internal NumberRules<TNumber> AddCheck(Func<TNumber, bool> isValid, Func<string, string> defaultMessage)
        => new(_steps.AddCheck(isValid, (property, _) => defaultMessage(property)));

    private static void ThrowIfNaN(TNumber limit, [CallerArgumentExpression(nameof(limit))] string? paramName = null)
    {
        if (TNumber.IsNaN(limit))
        {
            throw new ArgumentOutOfRangeException(paramName, "A limit must be a number, not NaN.");
        }
    }

    private static void ThrowIfInvalidRange(TNumber min, TNumber max)
    {
        ThrowIfNaN(min);
        ThrowIfNaN(max);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(min, max);
    }

    private Error NaNError() => RuleSteps<TNumber>.ToError(Property, ErrorCodes.InvalidObject, $"'{Property}' must be a number.");
}
