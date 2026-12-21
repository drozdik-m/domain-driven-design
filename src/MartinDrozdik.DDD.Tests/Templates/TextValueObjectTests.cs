using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Exceptions;
using MartinDrozdik.DDD.Templates;
using MartinDrozdik.DDD.Testing;
using MartinDrozdik.DDD.Texts;

namespace MartinDrozdik.DDD.Tests.Templates;

public class TextValueObjectTests
{
    [Fact]
    public void Create_returns_an_instance_holding_the_normalized_text()
    {
        // Arrange
        // Act
        var result = Slug.Create("  Invoice-Scans ");

        // Assert
        result.IsSuccess();
        Assert.Equal("invoice-scans", result.Value.Value);
        Assert.Equal("invoice-scans", result.Value.ToString());
    }

    [Theory]
    [InlineData(null, "SlugEmpty")]
    [InlineData("   ", "SlugEmpty")]
    [InlineData("far-too-long-slug", "SlugTooLong")]
    [InlineData("a_b", "InvalidObject")]
    public void Create_returns_the_error_of_the_first_failed_rule(string? value, string code)
    {
        // Arrange
        // Act
        var result = Slug.Create(value);

        // Assert
        result.IsFailure();
        Assert.Equal(new ErrorCode(code), result.Error.Code);
        Assert.Equal(nameof(Slug), Assert.Single(result.Error.Details).Key);
    }

    [Fact]
    public void CreateOrThrow_returns_the_instance()
    {
        // Arrange
        // Act
        var slug = Slug.CreateOrThrow("invoices");

        // Assert
        Assert.Equal("invoices", slug.Value);
    }

    [Fact]
    public void CreateOrThrow_throws_a_validation_exception_carrying_the_error()
    {
        // Arrange
        // Act
        var exception = Assert.Throws<BusinessRuleValidationException>(() => Slug.CreateOrThrow("far-too-long-slug"));

        // Assert
        Assert.Equal(new ErrorCode("SlugTooLong"), exception.Code);
        Assert.Equal(["A slug may be at most 15 characters long."], exception.DetailsDictionary[nameof(Slug)]);
    }

    [Fact]
    public void The_constructor_applies_the_rules_too()
    {
        // Arrange
        // Act
        var normalized = Slug.FromConstructor(" Invoices ");

        // Assert
        Assert.Equal("invoices", normalized.Value);
        Assert.Throws<BusinessRuleValidationException>(() => Slug.FromConstructor("far-too-long-slug"));
    }

    [Fact]
    public void Equality_compares_the_text()
    {
        // Arrange
        var value1 = Slug.CreateOrThrow("invoices");
        var value2 = Slug.CreateOrThrow(" Invoices ");
        var differentValue = Slug.CreateOrThrow("avatars");

        // Act
        // Assert
        EqualityAssert.TestEqualityComparer(comparer: value1, value1, value2, differentValue);
        EqualityAssert.TestEqualityOperators<ValueObject>(value1, value2, differentValue);
    }

    [Fact]
    public void Instances_of_different_types_holding_the_same_text_are_not_equal()
    {
        // Arrange
        var slug = Slug.CreateOrThrow("invoices");
        var tag = Tag.CreateOrThrow("invoices");

        // Act
        // Assert
        Assert.False(slug.Equals(tag));
        Assert.True(slug != tag);
    }

    [Fact]
    public void Create_throws_when_the_type_has_no_constructor_taking_the_text()
    {
        // Arrange
        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => WithoutTextConstructor.Create("text"));

        // Assert
        Assert.Contains(nameof(WithoutTextConstructor), exception.Message);
    }

    private sealed class Slug : TextValueObject<Slug>, ITextValueObject<Slug>
    {
        private Slug(string value)
            : base(value)
        {
        }

        public static TextRules Rules { get; } = TextRules.For(nameof(Slug))
            .Trim()
            .ToLowerInvariant()
            .NotEmpty().WithCode("SlugEmpty")
            .MaxLength(15).WithCode("SlugTooLong").WithMessage("A slug may be at most 15 characters long.")
            .Format(TextFormat.KebabCase);

        public static Slug FromConstructor(string value) => new(value);
    }

    private sealed class Tag : TextValueObject<Tag>, ITextValueObject<Tag>
    {
        private Tag(string value)
            : base(value)
        {
        }

        public static TextRules Rules { get; } = TextRules.For(nameof(Tag)).NotEmpty();
    }

    private sealed class WithoutTextConstructor : TextValueObject<WithoutTextConstructor>, ITextValueObject<WithoutTextConstructor>
    {
        public WithoutTextConstructor(int value)
            : base(value.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
        }

        public static TextRules Rules { get; } = TextRules.For(nameof(WithoutTextConstructor));
    }
}
