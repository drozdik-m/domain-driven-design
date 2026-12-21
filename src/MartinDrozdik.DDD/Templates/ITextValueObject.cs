using MartinDrozdik.DDD.Texts;

namespace MartinDrozdik.DDD.Templates;

/// <summary>
/// Gives a <see cref="TextValueObject{TSelf}"/> its <see cref="TextRules"/> and a way to call its constructor.
/// </summary>
/// <typeparam name="TSelf">The text value object itself.</typeparam>
public interface ITextValueObject<TSelf>
    where TSelf : TextValueObject<TSelf>, ITextValueObject<TSelf>
{
#pragma warning disable S2743 // Static members in a generic type - each TSelf has its own rules and constructor on purpose

    /// <summary>
    /// Gets the rules every value of <typeparamref name="TSelf"/> passes.
    /// </summary>
    /// <remarks>
    /// Read on every creation. Initialize it once, as <c>{ get; } = TextRules.For(...)</c>, not as <c>=&gt; TextRules.For(...)</c>.
    /// </remarks>
    static abstract TextRules Rules { get; }

    /// <summary>
    /// Calls the constructor of <typeparamref name="TSelf"/>.
    /// </summary>
    /// <remarks>
    /// Implement it explicitly, so it stays off the public API of the type:
    /// <code>
    /// static PersonName ITextValueObject&lt;PersonName&gt;.New(CheckedText&lt;PersonName&gt; text) => new(text);
    /// </code>
    /// Call <see cref="TextValueObject{TSelf}.Create(string?)"/>, <see cref="TextValueObject{TSelf}.CreateOrThrow(string?)"/> or <see cref="TextValueObject{TSelf}.Empty"/> instead.
    /// </remarks>
    /// <param name="text">The text, already checked.</param>
    /// <returns>The new instance.</returns>
    static abstract TSelf New(CheckedText<TSelf> text);

#pragma warning restore S2743
}
