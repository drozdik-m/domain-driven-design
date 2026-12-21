using MartinDrozdik.DDD.Errors;

namespace MartinDrozdik.DDD.Tests.Errors;

public class AggregateErrorTests
{
    [Fact]
    public void Details_join_the_details_of_all_errors_in_order()
    {
        // Arrange
        var first = new Error("A", "First.", [new ErrorDetail("Street", "Empty."), new ErrorDetail("Street", "Too short.")]);
        var second = new Error("B", "Second.", [new ErrorDetail("City", "Too long.")]);

        // Act
        var aggregate = AggregateError.Create("Invalid", "Several errors.", first, second);

        // Assert
        Assert.Equal([first, second], aggregate.Errors);
        Assert.Equal(
            [new ErrorDetail("Street", "Empty."), new ErrorDetail("Street", "Too short."), new ErrorDetail("City", "Too long.")],
            aggregate.Details);
    }

    [Fact]
    public void Errors_are_copied_from_the_source()
    {
        // Arrange
        var first = new Error("A", "First.", []);
        var source = new[] { first };

        // Act
        var aggregate = AggregateError.Create("Invalid", "Several errors.", source);
        source[0] = new Error("B", "Replaced.", []);

        // Assert
        Assert.Same(first, Assert.Single(aggregate.Errors));
    }
}
