using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Exceptions;
using MartinDrozdik.DDD.Extensions;
using MartinDrozdik.DDD.Numbers;
using MartinDrozdik.DDD.Results;

namespace MartinDrozdik.DDD.Templates;

/// <summary>
/// A <see cref="ValueObject"/> holding one number that passes the <see cref="NumberRules{TNumber}"/> of <typeparamref name="TSelf"/>.
/// </summary>
/// <remarks>
/// <para>
/// A derived class needs its rules, a constructor taking a <see cref="CheckedNumber{TSelf, TNumber}"/> and the <see cref="INumberValueObject{TSelf, TNumber}.New(CheckedNumber{TSelf, TNumber})"/> factory:
/// </para>
/// <code>
/// public sealed class Quantity(CheckedNumber&lt;Quantity, int&gt; number) : NumberValueObject&lt;Quantity, int&gt;(number), INumberValueObject&lt;Quantity, int&gt;
/// {
///     public static NumberRules&lt;int&gt; Rules { get; } = NumberRules&lt;int&gt;.For(nameof(OrderLine.Quantity)).Between(1, 100);
///
///     static Quantity INumberValueObject&lt;Quantity, int&gt;.New(CheckedNumber&lt;Quantity, int&gt; number) => new(number);
/// }
/// </code>
/// <para>
/// Rules are applied in the static Create methods.
/// </para>
/// <para>
/// Two instances are equal when they are of the same type and hold the same number.
/// A <c>Quantity</c> and a <c>Discount</c> holding the same number are not equal, and the compiler refuses to order them.
/// </para>
/// <para>
/// There is no arithmetic, because the result may break the rules. Compute with <see cref="Value"/> and pass the result to <see cref="Create(TNumber)"/>.
/// </para>
/// </remarks>
/// <typeparam name="TSelf">The derived class itself.</typeparam>
/// <typeparam name="TNumber">The type of the number, such as <see cref="int"/> or <see cref="decimal"/>.</typeparam>
[DebuggerDisplay("{Value}")]
#pragma warning disable S1210 // Equals, == and != come from ValueObject
public abstract class NumberValueObject<TSelf, TNumber> : ValueObject, IComparable<TSelf>
#pragma warning restore S1210
    where TSelf : NumberValueObject<TSelf, TNumber>, INumberValueObject<TSelf, TNumber>
    where TNumber : struct, INumber<TNumber>
{
#pragma warning disable S2743 // Static field in a generic type - each TSelf has its own placeholder on purpose
    private static TSelf? s_empty;
#pragma warning restore S2743

    /// <summary>
    /// Initializes a new instance of the <see cref="NumberValueObject{TSelf, TNumber}"/> class.
    /// </summary>
    /// <param name="number">The number, already checked by the <see cref="INumberValueObject{TSelf, TNumber}.Rules"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="number"/> is <c>default(CheckedNumber&lt;TSelf, TNumber&gt;)</c>.</exception>
    protected NumberValueObject(CheckedNumber<TSelf, TNumber> number)
    {
        // The default struct is the only checked number the library did not create
        Value = number.Value ?? throw new ArgumentException(
            $"Create a {typeof(TSelf).GetReadableName()} with {nameof(Create)}, {nameof(CreateOrThrow)} or {nameof(Empty)}.",
            nameof(number));
    }

    /// <summary>
    /// Gets a placeholder holding zero, built without the <see cref="INumberValueObject{TSelf, TNumber}.Rules"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Initialize a non-nullable property with it where no real value exists yet, such as the parameterless constructor EF Core uses,
    /// so the compiler does not warn about a null.
    /// </para>
    /// <para>
    /// The rules may refuse zero, so the placeholder may be an instance <see cref="Create(TNumber)"/> would never return.
    /// Replace it before the object is saved or used.
    /// It equals any other instance of <typeparamref name="TSelf"/> holding zero, so you cannot tell it from a real zero.
    /// </para>
    /// </remarks>
    public static TSelf Empty => s_empty ??= TSelf.New(new CheckedNumber<TSelf, TNumber>(TNumber.Zero));

    /// <summary>
    /// Gets the number, normalized by the <see cref="INumberValueObject{TSelf, TNumber}.Rules"/>.
    /// </summary>
    public TNumber Value { get; }

    /// <summary>
    /// Compares the numbers of two instances. A null is lower than any instance.
    /// </summary>
    /// <param name="left">The first object to compare.</param>
    /// <param name="right">The second object to compare.</param>
    /// <returns>True if <paramref name="left"/> is lower, else false.</returns>
    public static bool operator <(NumberValueObject<TSelf, TNumber>? left, NumberValueObject<TSelf, TNumber>? right)
        => Compare(left, right) < 0;

    /// <summary>
    /// Compares the numbers of two instances. A null is lower than any instance.
    /// </summary>
    /// <param name="left">The first object to compare.</param>
    /// <param name="right">The second object to compare.</param>
    /// <returns>True if <paramref name="left"/> is lower or equal, else false.</returns>
    public static bool operator <=(NumberValueObject<TSelf, TNumber>? left, NumberValueObject<TSelf, TNumber>? right)
        => Compare(left, right) <= 0;

    /// <summary>
    /// Compares the numbers of two instances. A null is lower than any instance.
    /// </summary>
    /// <param name="left">The first object to compare.</param>
    /// <param name="right">The second object to compare.</param>
    /// <returns>True if <paramref name="left"/> is higher, else false.</returns>
    public static bool operator >(NumberValueObject<TSelf, TNumber>? left, NumberValueObject<TSelf, TNumber>? right)
        => Compare(left, right) > 0;

    /// <summary>
    /// Compares the numbers of two instances. A null is lower than any instance.
    /// </summary>
    /// <param name="left">The first object to compare.</param>
    /// <param name="right">The second object to compare.</param>
    /// <returns>True if <paramref name="left"/> is higher or equal, else false.</returns>
    public static bool operator >=(NumberValueObject<TSelf, TNumber>? left, NumberValueObject<TSelf, TNumber>? right)
        => Compare(left, right) >= 0;

    /// <summary>
    /// Creates an instance from a number that may not be valid, such as user input.
    /// </summary>
    /// <param name="value">The number.</param>
    /// <returns>The instance, or the <see cref="Error"/> of the first rule the number fails.</returns>
    public static Result<TSelf, Error> Create(TNumber value)
        => TSelf.Rules.Apply(value).Map(number => TSelf.New(new CheckedNumber<TSelf, TNumber>(number)));

    /// <summary>
    /// Creates an instance from a number and throws when the number is not valid.
    /// </summary>
    /// <param name="value">The number.</param>
    /// <returns>The instance.</returns>
    /// <exception cref="BusinessRuleValidationException">The rules refuse the number. Carries the <see cref="Error"/> <see cref="Create(TNumber)"/> returns.</exception>
    public static TSelf CreateOrThrow(TNumber value)
        => TSelf.New(new CheckedNumber<TSelf, TNumber>(TSelf.Rules.ApplyOrThrow(value)));

    /// <inheritdoc />
    public int CompareTo(TSelf? other) => Compare(this, other);

    /// <summary>
    /// Writes the number in the invariant culture. Format <see cref="Value"/> for text shown to a user.
    /// </summary>
    /// <returns>The number as a text.</returns>
    public override string ToString() => Value.ToString(null, CultureInfo.InvariantCulture);

    /// <inheritdoc />
    protected override IEnumerable<object?> GetEqualityComponents()
    {
        yield return typeof(TSelf);
        yield return Value;
    }

    private static int Compare(NumberValueObject<TSelf, TNumber>? left, NumberValueObject<TSelf, TNumber>? right)
    {
        if (left is null)
        {
            return right is null ? 0 : -1;
        }

        return right is null ? 1 : left.Value.CompareTo(right.Value);
    }
}
