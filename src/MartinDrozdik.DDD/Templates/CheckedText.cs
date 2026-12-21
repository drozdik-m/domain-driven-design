using System.Diagnostics;

namespace MartinDrozdik.DDD.Templates;

/// <summary>
/// A text the <see cref="ITextValueObject{TSelf}.Rules"/> of <typeparamref name="TSelf"/> accepted, or the text of the <see cref="TextValueObject{TSelf}.Empty"/> placeholder.
/// </summary>
/// <remarks>
/// <para>
/// Can only be created at safe places in the library.
/// </para>
/// <para>
/// <c>default(CheckedText&lt;TSelf&gt;)</c> holds no text, and the constructor of <see cref="TextValueObject{TSelf}"/> refuses it.
/// </para>
/// </remarks>
/// <typeparam name="TSelf">The text value object the text was checked for.</typeparam>
[DebuggerDisplay("{Value}")]
public readonly struct CheckedText<TSelf>
    where TSelf : TextValueObject<TSelf>, ITextValueObject<TSelf>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CheckedText{TSelf}"/> struct.
    /// </summary>
    /// <param name="value">The checked text.</param>
    internal CheckedText(string value)
    {
        Value = value;
    }

    /// <summary>
    /// Gets the checked text, or null for <c>default(CheckedText&lt;TSelf&gt;)</c>.
    /// </summary>
    public string? Value { get; }

    /// <inheritdoc />
    public override string ToString() => Value ?? string.Empty;
}
