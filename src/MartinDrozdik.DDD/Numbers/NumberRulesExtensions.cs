using System.Globalization;
using System.Numerics;

namespace MartinDrozdik.DDD.Numbers;

/// <summary>
/// The <see cref="NumberRules{TNumber}"/> for types with decimal places, such as <see cref="decimal"/> and <see cref="double"/>.
/// </summary>
public static class NumberRulesExtensions
{
    /// <summary>
    /// Rounds the number instead of refusing its extra decimal places.
    /// </summary>
    /// <param name="rules">The rules to extend.</param>
    /// <param name="decimals">The most decimal places to keep.</param>
    /// <param name="mode">How to round, such as <see cref="MidpointRounding.AwayFromZero"/> to round 0.125 to 0.13 or <see cref="MidpointRounding.ToEven"/> to round it to 0.12.</param>
    /// <typeparam name="TNumber">The type of the number.</typeparam>
    /// <returns>The rules with the normalization added.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><typeparamref name="TNumber"/> cannot round to <paramref name="decimals"/> places.</exception>
    public static NumberRules<TNumber> Round<TNumber>(this NumberRules<TNumber> rules, int decimals, MidpointRounding mode)
        where TNumber : struct, IFloatingPoint<TNumber>
    {
        ArgumentNullException.ThrowIfNull(rules);
        ThrowIfCannotRound<TNumber>(decimals, mode);
        return rules.Normalize(value => TNumber.Round(value, decimals, mode));
    }

    /// <summary>
    /// Refuses a number with more than <paramref name="maxDecimals"/> decimal places. Trailing zeros do not count.
    /// </summary>
    /// <remarks>
    /// Prefer <see cref="decimal"/> for it. In <see cref="double"/>, <c>0.1 + 0.2</c> is <c>0.30000000000000004</c>, which has more than two places.
    /// </remarks>
    /// <param name="rules">The rules to extend.</param>
    /// <param name="maxDecimals">The most decimal places allowed.</param>
    /// <typeparam name="TNumber">The type of the number.</typeparam>
    /// <returns>The rules with the check added.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><typeparamref name="TNumber"/> cannot round to <paramref name="maxDecimals"/> places.</exception>
    public static NumberRules<TNumber> MaxDecimals<TNumber>(this NumberRules<TNumber> rules, int maxDecimals)
        where TNumber : struct, IFloatingPoint<TNumber>
    {
        ArgumentNullException.ThrowIfNull(rules);
        ThrowIfCannotRound<TNumber>(maxDecimals, MidpointRounding.ToEven);
        return rules.AddCheck(
            value => TNumber.Round(value, maxDecimals, MidpointRounding.ToEven) == value,
            property => string.Create(CultureInfo.InvariantCulture, $"'{property}' must have at most {maxDecimals} decimal places."));
    }

    /// <summary>
    /// Fails while the rules are built, not when the first number arrives. <see cref="decimal"/>, for example, allows 28 decimal places.
    /// </summary>
    private static void ThrowIfCannotRound<TNumber>(int decimals, MidpointRounding mode)
        where TNumber : struct, IFloatingPoint<TNumber>
        => _ = TNumber.Round(TNumber.Zero, decimals, mode);
}
