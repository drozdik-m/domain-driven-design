using System.Diagnostics;
using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Exceptions;
using MartinDrozdik.DDD.Extensions;
using MartinDrozdik.DDD.Results;
using MartinDrozdik.DDD.Texts;

namespace MartinDrozdik.DDD.Templates;

/// <summary>
/// A <see cref="ValueObject"/> holding one text that passes the <see cref="TextRules"/> of <typeparamref name="TSelf"/>.
/// </summary>
/// <remarks>
/// <para>
/// A derived class needs its rules, a constructor taking a <see cref="CheckedText{TSelf}"/> and the <see cref="ITextValueObject{TSelf}.New(CheckedText{TSelf})"/> factory:
/// </para>
/// <code>
/// public sealed class PersonName(CheckedText&lt;PersonName&gt; text) : TextValueObject&lt;PersonName&gt;(text), ITextValueObject&lt;PersonName&gt;
/// {
///     public static TextRules Rules { get; } = TextRules.For(nameof(Person.Name)).Trim().NotEmpty().MaxLength(100);
///
///     static PersonName ITextValueObject&lt;PersonName&gt;.New(CheckedText&lt;PersonName&gt; text) => new(text);
/// }
/// </code>
/// <para>
/// Rules are applied in the static Create methods.
/// </para>
/// <para>
/// Two instances are equal when they are of the same type and hold the same text, compared ordinally.
/// A <c>PersonName</c> and a <c>CityName</c> holding the same text are not equal.
/// </para>
/// </remarks>
/// <typeparam name="TSelf">The derived class itself.</typeparam>
[DebuggerDisplay("{Value}")]
public abstract class TextValueObject<TSelf> : ValueObject
    where TSelf : TextValueObject<TSelf>, ITextValueObject<TSelf>
{
#pragma warning disable S2743 // Static field in a generic type - each TSelf has its own placeholder on purpose
    private static TSelf? s_empty;
#pragma warning restore S2743

    /// <summary>
    /// Initializes a new instance of the <see cref="TextValueObject{TSelf}"/> class.
    /// </summary>
    /// <param name="text">The text, already checked by the <see cref="ITextValueObject{TSelf}.Rules"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="text"/> is <c>default(CheckedText&lt;TSelf&gt;)</c>.</exception>
    protected TextValueObject(CheckedText<TSelf> text)
    {
        // The default struct is the only checked text the library did not create
        Value = text.Value ?? throw new ArgumentException(
            $"Create a {typeof(TSelf).GetReadableName()} with {nameof(Create)}, {nameof(CreateOrThrow)} or {nameof(Empty)}.",
            nameof(text));
    }

    /// <summary>
    /// Gets a placeholder holding <see cref="string.Empty"/>, built without the <see cref="ITextValueObject{TSelf}.Rules"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Initialize a non-nullable property with it where no real value exists yet, such as the parameterless constructor EF Core uses,
    /// so the compiler does not warn about a null.
    /// </para>
    /// <para>
    /// The rules may refuse an empty text, so the placeholder may be an instance <see cref="Create(string?)"/> would never return.
    /// Replace it before the object is saved or used.
    /// It equals any other instance of <typeparamref name="TSelf"/> holding an empty text.
    /// </para>
    /// </remarks>
    public static TSelf Empty => s_empty ??= TSelf.New(new CheckedText<TSelf>(string.Empty));

    /// <summary>
    /// Gets the text, normalized by the <see cref="ITextValueObject{TSelf}.Rules"/>.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Creates an instance from a text that may not be valid, such as user input.
    /// </summary>
    /// <param name="value">The text. A null text counts as empty.</param>
    /// <returns>The instance, or the <see cref="Error"/> of the first rule the text fails.</returns>
    public static Result<TSelf, Error> Create(string? value)
        => TSelf.Rules.Apply(value).Map(text => TSelf.New(new CheckedText<TSelf>(text)));

    /// <summary>
    /// Creates an instance from a text and throws when the text is not valid.
    /// </summary>
    /// <param name="value">The text. A null text counts as empty.</param>
    /// <returns>The instance.</returns>
    /// <exception cref="BusinessRuleValidationException">The rules refuse the text. Carries the <see cref="Error"/> <see cref="Create(string?)"/> returns.</exception>
    public static TSelf CreateOrThrow(string? value)
        => TSelf.New(new CheckedText<TSelf>(TSelf.Rules.ApplyOrThrow(value)));

    /// <inheritdoc />
    public override string ToString() => Value;

    /// <inheritdoc />
    protected override IEnumerable<object?> GetEqualityComponents()
    {
        yield return typeof(TSelf);
        yield return Value;
    }
}
