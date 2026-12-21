using System.Text.RegularExpressions;
using MartinDrozdik.DDD.Enumerations;

namespace MartinDrozdik.DDD.Texts;

/// <summary>
/// A naming convention a text must follow, checked by <see cref="TextRules.Format(TextFormat)"/>.
/// </summary>
/// <remarks>
/// For any other shape, use <see cref="TextRules.Matches(Regex)"/>.
/// </remarks>
public sealed partial class TextFormat : StaticEnumeration<TextFormat>
{
    /// <summary>
    /// Lowercase letters and digits in words joined by single hyphens, such as <c>invoice-scans</c>.
    /// </summary>
    public static readonly TextFormat KebabCase = new(new EnumerationName("kebab-case"), "invoice-scans", KebabCaseRegex());

    /// <summary>
    /// Lowercase letters and digits in words joined by single underscores, such as <c>invoice_scans</c>.
    /// </summary>
    public static readonly TextFormat SnakeCase = new(new EnumerationName("snake_case"), "invoice_scans", SnakeCaseRegex());

    /// <summary>
    /// Letters and digits starting with an uppercase letter, such as <c>InvoiceScans</c>.
    /// </summary>
    public static readonly TextFormat PascalCase = new(new EnumerationName("PascalCase"), "InvoiceScans", PascalCaseRegex());

    /// <summary>
    /// Letters and digits starting with a lowercase letter, such as <c>invoiceScans</c>.
    /// </summary>
    public static readonly TextFormat CamelCase = new(new EnumerationName("camelCase"), "invoiceScans", CamelCaseRegex());

    private readonly Regex _regex;

    /// <summary>
    /// Initializes a new instance of the <see cref="TextFormat"/> class.
    /// </summary>
    /// <param name="name">The name of the format, written the way the format writes it.</param>
    /// <param name="example">A text that follows the format.</param>
    /// <param name="regex">The expression a text must match.</param>
    private TextFormat(EnumerationName name, string example, Regex regex)
        : base(name)
    {
        Example = example;
        _regex = regex;
    }

    /// <summary>
    /// Gets a text that follows the format, used in the default error message.
    /// </summary>
    public string Example { get; }

    /// <summary>
    /// Decides whether a text follows the format.
    /// </summary>
    /// <param name="value">The text to check.</param>
    /// <returns>True when the text follows the format, else false.</returns>
    public bool IsSatisfiedBy(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return _regex.IsMatch(value);
    }

    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex KebabCaseRegex();

    [GeneratedRegex(@"^[a-z0-9]+(_[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex SnakeCaseRegex();

    [GeneratedRegex(@"^[A-Z][A-Za-z0-9]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PascalCaseRegex();

    [GeneratedRegex(@"^[a-z][A-Za-z0-9]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex CamelCaseRegex();
}
