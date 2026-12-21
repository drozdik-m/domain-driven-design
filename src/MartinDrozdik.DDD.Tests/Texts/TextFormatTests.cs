using MartinDrozdik.DDD.Texts;

namespace MartinDrozdik.DDD.Tests.Texts;

public class TextFormatTests
{
    public static TheoryData<string, string, bool> Cases => new()
    {
        { "kebab-case", "invoice-scans", true },
        { "kebab-case", "v1", true },
        { "kebab-case", "2024-report", true },
        { "kebab-case", "invoice", true },
        { "kebab-case", "Invoice-scans", false },
        { "kebab-case", "invoice--scans", false },
        { "kebab-case", "-invoice", false },
        { "kebab-case", "invoice-", false },
        { "kebab-case", "invoice_scans", false },
        { "kebab-case", "invoice-scans\n", false },
        { "kebab-case", string.Empty, false },
        { "snake_case", "invoice_scans", true },
        { "snake_case", "invoice", true },
        { "snake_case", "invoice__scans", false },
        { "snake_case", "_invoice", false },
        { "snake_case", "invoice-scans", false },
        { "PascalCase", "InvoiceScans", true },
        { "PascalCase", "Invoice2024", true },
        { "PascalCase", "I", true },
        { "PascalCase", "invoiceScans", false },
        { "PascalCase", "Invoice-Scans", false },
        { "PascalCase", "2024Invoice", false },
        { "PascalCase", "Faktura\u010C", false },
        { "camelCase", "invoiceScans", true },
        { "camelCase", "invoice", true },
        { "camelCase", "InvoiceScans", false },
        { "camelCase", "invoice_scans", false },
        { "camelCase", string.Empty, false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void IsSatisfiedBy_accepts_only_texts_in_the_format(string format, string value, bool expected)
    {
        // Arrange
        var textFormat = TextFormat.FromName(format).Value;

        // Act
        var isSatisfied = textFormat.IsSatisfiedBy(value);

        // Assert
        Assert.Equal(expected, isSatisfied);
    }

    [Fact]
    public void Every_example_follows_its_own_format()
    {
        // Arrange
        var formats = TextFormat.GetAll().ToArray();

        // Act
        // Assert
        Assert.Equal(4, formats.Length);
        Assert.All(formats, format => Assert.True(format.IsSatisfiedBy(format.Example)));
    }
}
