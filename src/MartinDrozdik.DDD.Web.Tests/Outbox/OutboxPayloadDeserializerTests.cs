using System.Text.Json;
using MartinDrozdik.DDD.Outbox;
using MartinDrozdik.DDD.Outbox.Exceptions;
using MartinDrozdik.DDD.Web.Outbox;
using MartinDrozdik.DDD.Web.Outbox.Models;
using MartinDrozdik.DDD.Web.Outbox.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MartinDrozdik.DDD.Web.Tests.Outbox;

/// <summary>
/// Verifies that every outbox reads its stored payloads with its own serializer options, through one service.
/// </summary>
public class OutboxPayloadDeserializerTests
{
    [Fact]
    public void The_deserializer_of_an_outbox_reads_with_the_serializer_options_configured_for_that_outbox()
    {
        // Arrange
        // The web options name members in camel case, the default needs the exact C# name
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.AddOutbox<WebDbContext>(
            options => options.SerializerOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web),
            config => config.WithMessage<GreetingMessage, GreetingMessageHandler>());
        using var host = builder.Build();
        var deserializer = host.Services.GetRequiredService<OutboxPayloadDeserializer<WebDbContext>>();

        // Act
        var message = deserializer.Deserialize<GreetingMessage>(new OutboxPayload("""{"text":"hello"}"""));

        // Assert
        Assert.Equal(new GreetingMessage("hello"), message);
    }

    [Fact]
    public void Two_outboxes_read_the_same_payload_each_with_their_own_serializer_options()
    {
        // Arrange
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.AddOutbox<WebDbContext>(
            options => options.SerializerOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web),
            config => config.WithMessage<GreetingMessage, GreetingMessageHandler>());
        builder.AddOutbox<StrictDbContext>(config => config.WithMessage<GreetingMessage, GreetingMessageHandler>());
        using var host = builder.Build();
        var strict = host.Services.GetRequiredService<OutboxPayloadDeserializer<StrictDbContext>>();
        var payload = new OutboxPayload("""{"text":"hello"}""");

        // Act
        var read = () => strict.Deserialize<GreetingMessage>(payload);

        // Assert
        var exception = Assert.Throws<OutboxException>(read);
        Assert.Contains("could not be deserialized", exception.Message, StringComparison.Ordinal);
        Assert.Equal(new GreetingMessage("hello"), host.Services.GetRequiredService<OutboxPayloadDeserializer<WebDbContext>>().Deserialize<GreetingMessage>(payload));
    }

    [Fact]
    public void A_payload_of_null_throws_an_outbox_exception()
    {
        // Arrange
        var deserializer = new OutboxPayloadDeserializer(new JsonSerializerOptions(JsonSerializerDefaults.Web));

        // Act
        var read = () => deserializer.Deserialize<GreetingMessage>(new OutboxPayload("null"));

        // Assert
        var exception = Assert.Throws<OutboxException>(read);
        Assert.Contains("deserialized to null", exception.Message, StringComparison.Ordinal);
    }

    private sealed record GreetingMessage(string Text) : IOutboxMessage
    {
        public static OutboxMessageType MessageType => "deserializer.greeting.v1";
    }

    private sealed class GreetingMessageHandler : IOutboxMessageHandler<GreetingMessage>
    {
        public Task HandleAsync(GreetingMessage message, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class WebDbContext(DbContextOptions<WebDbContext> options) : DbContext(options);

    private sealed class StrictDbContext(DbContextOptions<StrictDbContext> options) : DbContext(options);
}
