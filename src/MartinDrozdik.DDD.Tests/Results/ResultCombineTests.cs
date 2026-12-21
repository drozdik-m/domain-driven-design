using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Errors.WellKnown;
using MartinDrozdik.DDD.Extensions;
using MartinDrozdik.DDD.Results;
using MartinDrozdik.DDD.Testing;
using MartinDrozdik.DDD.Texts;

namespace MartinDrozdik.DDD.Tests.Results;

public class ResultCombineTests
{
    private static readonly Error StreetEmpty = new ErrorBuilder()
        .WithCode("StreetEmpty")
        .WithMessage("The street must not be empty.")
        .WithDetail("Street", "The street must not be empty.")
        .Build();

    private static readonly Error CityTooLong = new ErrorBuilder()
        .WithCode("CityTooLong")
        .WithMessage("The city is too long.")
        .WithDetail("City", "The city is too long.")
        .Build();

    [Fact]
    public void Combine_returns_the_values_in_order_when_all_succeed()
    {
        // Arrange
        var first = Result.Success<string, Error>("Main 1");
        var second = Result.Success<int, Error>(42);
        var third = Result.Success<bool, Error>(true);

        // Act
        var result = Result.Combine(first, second, third);

        // Assert
        result.IsSuccess();
        Assert.Equal(("Main 1", 42, true), result.Value);
    }

    [Fact]
    public void Combine_returns_the_single_error_unchanged()
    {
        // Arrange
        var street = Result.Failure<string, Error>(StreetEmpty);
        var city = Result.Success<string, Error>("Prague");

        // Act
        var result = Result.Combine(street, city);

        // Assert
        result.IsFailure();
        Assert.Same(StreetEmpty, result.Error);
    }

    [Fact]
    public void Combine_aggregates_several_errors_and_joins_their_details()
    {
        // Arrange
        var street = Result.Failure<string, Error>(StreetEmpty);
        var city = Result.Failure<string, Error>(CityTooLong);

        // Act
        var result = Result.Combine(street, city);

        // Assert
        var error = Assert.IsType<AggregateError>(result.Error);
        Assert.Equal(ErrorCodes.InvalidObject, error.Code);
        Assert.Equal("Invariants have been violated.", error.Message);
        Assert.Equal([StreetEmpty, CityTooLong], error.Errors);
        Assert.Equal([new ErrorDetail("Street", StreetEmpty.Message), new ErrorDetail("City", CityTooLong.Message)], error.Details);
    }

    [Fact]
    public void Combine_of_six_results_skips_the_successes_between_failures()
    {
        // Arrange
        var success = Result.Success<string, Error>("ok");
        var street = Result.Failure<string, Error>(StreetEmpty);
        var city = Result.Failure<string, Error>(CityTooLong);

        // Act
        var result = Result.Combine(success, street, success, success, city, success);

        // Assert
        var error = Assert.IsType<AggregateError>(result.Error);
        Assert.Equal([StreetEmpty, CityTooLong], error.Errors);
    }

    [Fact]
    public void Combine_reports_every_invalid_text_property_at_once()
    {
        // Arrange
        var line = TextRules.For("Line").Trim().NotEmpty().MaxLength(5);

        // Act
        var result = Result.Combine(
            line.WithProperty("Street").Apply("   "),
            line.WithProperty("City").Apply("Prague"));
        var exception = result.Error.ToValidationException();

        // Assert
        Assert.Equal(["'Street' must not be empty."], exception.DetailsDictionary["Street"]);
        Assert.Equal(["'City' must be at most 5 characters long, but it is 6."], exception.DetailsDictionary["City"]);
    }
}
