using System.Numerics;
using MartinDrozdik.DDD.Numbers;

namespace MartinDrozdik.DDD.Templates;

/// <summary>
/// Gives a <see cref="NumberValueObject{TSelf, TNumber}"/> its <see cref="NumberRules{TNumber}"/> and a way to call its constructor.
/// </summary>
/// <typeparam name="TSelf">The number value object itself.</typeparam>
/// <typeparam name="TNumber">The type of the number.</typeparam>
public interface INumberValueObject<TSelf, TNumber>
    where TSelf : NumberValueObject<TSelf, TNumber>, INumberValueObject<TSelf, TNumber>
    where TNumber : struct, INumber<TNumber>
{
#pragma warning disable S2743 // Static members in a generic type - each TSelf has its own rules and constructor on purpose

    /// <summary>
    /// Gets the rules every value of <typeparamref name="TSelf"/> passes.
    /// </summary>
    /// <remarks>
    /// Read on every creation. Initialize it once, as <c>{ get; } = NumberRules&lt;int&gt;.For(...)</c>, not as <c>=&gt; NumberRules&lt;int&gt;.For(...)</c>.
    /// </remarks>
    static abstract NumberRules<TNumber> Rules { get; }

    /// <summary>
    /// Calls the constructor of <typeparamref name="TSelf"/>.
    /// </summary>
    /// <remarks>
    /// Implement it explicitly, so it stays off the public API of the type:
    /// <code>
    /// static Quantity INumberValueObject&lt;Quantity, int&gt;.New(CheckedNumber&lt;Quantity, int&gt; number) => new(number);
    /// </code>
    /// Call <see cref="NumberValueObject{TSelf, TNumber}.Create(TNumber)"/>, <see cref="NumberValueObject{TSelf, TNumber}.CreateOrThrow(TNumber)"/> or <see cref="NumberValueObject{TSelf, TNumber}.Empty"/> instead.
    /// </remarks>
    /// <param name="number">The number, already checked.</param>
    /// <returns>The new instance.</returns>
    static abstract TSelf New(CheckedNumber<TSelf, TNumber> number);

#pragma warning restore S2743
}
