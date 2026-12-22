using System.Diagnostics;
using System.Globalization;
using System.Numerics;

namespace MartinDrozdik.DDD.Templates;

/// <summary>
/// A number the <see cref="INumberValueObject{TSelf, TNumber}.Rules"/> of <typeparamref name="TSelf"/> accepted, or the zero of the <see cref="NumberValueObject{TSelf, TNumber}.Empty"/> placeholder.
/// </summary>
/// <remarks>
/// <para>
/// Can only be created at safe places in the library.
/// </para>
/// <para>
/// <c>default(CheckedNumber&lt;TSelf, TNumber&gt;)</c> holds no number, and the constructor of <see cref="NumberValueObject{TSelf, TNumber}"/> refuses it.
/// </para>
/// </remarks>
/// <typeparam name="TSelf">The number value object the number was checked for.</typeparam>
/// <typeparam name="TNumber">The type of the number.</typeparam>
[DebuggerDisplay("{Value}")]
public readonly struct CheckedNumber<TSelf, TNumber>
    where TSelf : NumberValueObject<TSelf, TNumber>, INumberValueObject<TSelf, TNumber>
    where TNumber : struct, INumber<TNumber>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CheckedNumber{TSelf, TNumber}"/> struct.
    /// </summary>
    /// <param name="value">The checked number.</param>
    internal CheckedNumber(TNumber value)
    {
        Value = value;
    }

    /// <summary>
    /// Gets the checked number, or null for <c>default(CheckedNumber&lt;TSelf, TNumber&gt;)</c>.
    /// </summary>
    public TNumber? Value { get; }

    /// <inheritdoc />
    public override string ToString() => Value?.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty;
}
