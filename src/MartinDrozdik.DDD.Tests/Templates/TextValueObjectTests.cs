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
    public void The_constructor_refuses_a_default_checked_text()
    {
        // Arrange
        // Act
        // Assert
        // default(CheckedText<T>) is the only checked text outside code can make, and it holds no text
        Assert.Throws<ArgumentException>(() => Slug.FromConstructor(default));
        Assert.Throws<ArgumentException>(() => Tag.FromConstructor(default));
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
    public void Empty_holds_an_empty_text_the_rules_would_refuse()
    {
        // Arrange
        // Act
        var empty = Slug.Empty;

        // Assert
        Assert.Equal(string.Empty, empty.Value);
        Assert.True(Slug.Create(string.Empty).IsFailure);
    }

    [Fact]
    public void Empty_is_the_same_instance_on_every_read()
    {
        // Arrange
        // Act
        var first = Slug.Empty;
        var second = Slug.Empty;

        // Assert
        Assert.Same(first, second);
    }

    [Fact]
    public void Empty_equals_a_valid_empty_instance_but_not_the_empty_of_another_type()
    {
        // Arrange
        var created = Note.CreateOrThrow(null);

        // Act
        // Assert
        Assert.Equal(Note.Empty, created);
        Assert.NotEqual<ValueObject>(Note.Empty, Tag.Empty);
    }

    [Fact]
    public void Create_and_CreateOrThrow_apply_the_rules_once_each()
    {
        // Arrange
        Counted.Applications = 0;

        // Act
        Counted.Create("text");
        Counted.CreateOrThrow("text");

        // Assert
        Assert.Equal(2, Counted.Applications);
    }

    // The private constructor form
    private sealed class Slug : TextValueObject<Slug>, ITextValueObject<Slug>
    {
        private Slug(CheckedText<Slug> text)
            : base(text)
        {
        }

        public static TextRules Rules { get; } = TextRules.For(nameof(Slug))
            .Trim()
            .ToLowerInvariant()
            .NotEmpty().WithCode("SlugEmpty")
            .MaxLength(15).WithCode("SlugTooLong").WithMessage("A slug may be at most 15 characters long.")
            .Format(TextFormat.KebabCase);

        public static Slug FromConstructor(CheckedText<Slug> text) => new(text);

        static Slug ITextValueObject<Slug>.New(CheckedText<Slug> text) => new(text);
    }

    // The primary constructor form, public because nobody outside the library can make a checked text
    private sealed class Tag(CheckedText<Tag> text) : TextValueObject<Tag>(text), ITextValueObject<Tag>
    {
        public static TextRules Rules { get; } = TextRules.For(nameof(Tag)).NotEmpty();

        public static Tag FromConstructor(CheckedText<Tag> text) => new(text);

        static Tag ITextValueObject<Tag>.New(CheckedText<Tag> text) => new(text);
    }

    private sealed class Note(CheckedText<Note> text) : TextValueObject<Note>(text), ITextValueObject<Note>
    {
        public static TextRules Rules { get; } = TextRules.For(nameof(Note)).Trim();

        static Note ITextValueObject<Note>.New(CheckedText<Note> text) => new(text);
    }

    private sealed class Counted(CheckedText<Counted> text) : TextValueObject<Counted>(text), ITextValueObject<Counted>
    {
        public static int Applications { get; set; }

        public static TextRules Rules { get; } = TextRules.For(nameof(Counted)).Normalize(value =>
        {
            Applications++;
            return value;
        });

        static Counted ITextValueObject<Counted>.New(CheckedText<Counted> text) => new(text);
    }
}
