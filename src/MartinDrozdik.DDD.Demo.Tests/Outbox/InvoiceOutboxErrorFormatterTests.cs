using MartinDrozdik.DDD.Demo.Context;
using MartinDrozdik.DDD.Web.Environments;
using MartinDrozdik.DDD.Web.Outbox.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace MartinDrozdik.DDD.Demo.Tests.Outbox;

/// <summary>
/// Verifies the demo stores the whole exception of a failed delivery only in development.
/// </summary>
public class InvoiceOutboxErrorFormatterTests(ITestOutputHelper testOutputHelper)
{
    public static TheoryData<string> OtherEnvironments =>
    [
        AppEnvironments.Testing,
        Environments.Staging,
        Environments.Production,
    ];

    [Fact]
    public void In_development_the_outbox_stores_the_full_exception_of_a_failed_delivery()
    {
        // Arrange
        using var app = new DemoAppBuilder(testOutputHelper).WithEnvironment(Environments.Development).Build();

        // Act
        var formatter = app.Services.GetRequiredService<IOptions<OutboxOptions<InvoiceDbContext>>>().Value.ErrorFormatter;

        // Assert
        Assert.Equal<Func<Exception, string>>(OutboxErrorFormatters.FormatFullSensitiveDetail, formatter);
    }

    [Theory]
    [MemberData(nameof(OtherEnvironments))]
    public void Outside_development_the_outbox_stores_only_the_type_and_message_of_a_failed_delivery(string environment)
    {
        // Arrange
        using var app = new DemoAppBuilder(testOutputHelper).WithEnvironment(environment).Build();

        // Act
        var formatter = app.Services.GetRequiredService<IOptions<OutboxOptions<InvoiceDbContext>>>().Value.ErrorFormatter;

        // Assert
        Assert.Equal<Func<Exception, string>>(OutboxErrorFormatters.FormatTypeAndMessage, formatter);
    }
}
