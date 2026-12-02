using MartinDrozdik.DDD.Outbox;
using MartinDrozdik.DDD.Outbox.Exceptions;
using MartinDrozdik.DDD.Testing.Outbox;
using MartinDrozdik.DDD.Web.Outbox.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MartinDrozdik.DDD.Web.Tests.Outbox;

/// <summary>
/// Verifies that a payload that cannot be read back is refused when it is enqueued, and dead-lettered when it is already stored.
/// </summary>
/// <remarks>
/// Runs on <see cref="OutboxInstancesTestBase"/>, whose context is registered without detailed errors, as in production.
/// </remarks>
public sealed class OutboxPayloadTests : OutboxInstancesTestBase
{
    [Fact]
    public async Task A_stored_row_with_a_blank_payload_does_not_block_the_outbox_without_detailed_errors()
    {
        // Arrange
        // Between two healthy messages, as in OutboxProcessorTests, but without detailed errors
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        await EnqueueAsync(instance, [new InstanceMessage("before")]);
        Time.Advance(TimeSpan.FromSeconds(1));
        var unreadableId = await AddRawRowAsync(instance, InstanceMessage.MessageType.Key, " ", Time.GetUtcNow().UtcDateTime);
        Time.Advance(TimeSpan.FromSeconds(1));
        await EnqueueAsync(instance, [new InstanceMessage("after")]);

        // Act
        var result = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, result.Dispatched);
        Assert.Equal(["before", "after"], Hooks.Handled);

        await using var scope = instance.Services.CreateAsyncScope();
        var unreadable = await scope.ServiceProvider.GetRequiredService<InstanceDbContext>()
            .Set<OutboxMessage>()
            .Where(m => m.Id == unreadableId)
            .Select(m => new { m.FailedAt, m.LastError })
            .SingleAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(unreadable.FailedAt);
        Assert.Contains("could not be read", unreadable.LastError, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"Number":42}""")]
    [InlineData("""{"Text":null}""")]
    [InlineData("""{"Text":"a","Extra":1}""")]
    public async Task A_stored_payload_that_no_longer_fits_its_type_is_dead_lettered_instead_of_delivered(string payload)
    {
        // Arrange
        // E.g. a v1 row read by a type that gained a required member without a key bump
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            static options => options.RetryDelays = []);
        await AddRawRowAsync(instance, InstanceMessage.MessageType.Key, payload, InitialTime.UtcDateTime);

        // Act
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(Hooks.Handled);
        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.Null(message.ProcessedAt);
        Assert.NotNull(message.FailedAt);
    }

    [Fact]
    public async Task Enqueuing_a_type_that_only_shares_the_key_of_a_registered_type_throws()
    {
        // Arrange
        // ImpostorMessage is registered nowhere, it only reuses the key of InstanceMessage
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        await using var scope = instance.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>();

        // Act
        var exception = Record.Exception(() => outbox.AddOnSave(context, new ImpostorMessage(42)));

        // Assert
        Assert.IsType<OutboxException>(exception);
    }

    [Fact]
    public async Task A_type_sharing_the_key_of_a_registered_type_is_never_handed_to_the_handler_of_that_type()
    {
        // Arrange
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        try
        {
            await EnqueueAsync(instance, [new ImpostorMessage(42)]);
        }
        catch (OutboxException)
        {
            // Rejected at enqueue time, which is the fix
        }

        // Act
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // {"Number":42} read as a InstanceMessage is a InstanceMessage with a null Text
        Assert.Empty(Hooks.Handled);
    }

    [Fact]
    public async Task Enqueuing_a_message_with_null_in_a_non_nullable_member_throws_an_outbox_exception()
    {
        // Arrange
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        await using var scope = instance.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>();

        // Act
        var exception = Record.Exception(() => outbox.AddOnSave(context, new InstanceMessage(null!)));

        // Assert
        Assert.IsType<OutboxException>(exception);
    }

    [Fact]
    public async Task Enqueuing_a_message_whose_members_collide_in_json_throws_an_outbox_exception()
    {
        // Arrange
        // Url and URL are both "url" under the camel case naming of the web serializer options
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<CollidingMessage, CollidingMessageHandler>(),
            static options => options.SerializerOptions = System.Text.Json.JsonSerializerOptions.Web);
        await using var scope = instance.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>();

        // Act
        var exception = Record.Exception(() => outbox.AddOnSave(context, new CollidingMessage("https://a.example", "https://b.example")));

        // Assert
        Assert.IsType<OutboxException>(exception);
    }

    /// <summary>
    /// A different message that happens to declare the key of <see cref="OutboxInstancesTestBase.InstanceMessage"/>, e.g. copied from it or from another context.
    /// </summary>
    private sealed record ImpostorMessage(int Number) : IOutboxMessage
    {
        public static OutboxMessageType MessageType => "instance.message.v1";
    }

    /// <summary>
    /// A message with two members that serialize under one JSON name.
    /// </summary>
    private sealed record CollidingMessage(string Url, string URL) : IOutboxMessage
    {
        public static OutboxMessageType MessageType => "payload.colliding-message.v1";
    }

    private sealed class CollidingMessageHandler(InstanceHandlerHooks hooks) : IOutboxMessageHandler<CollidingMessage>
    {
        public Task HandleAsync(CollidingMessage message, CancellationToken cancellationToken)
        {
            hooks.Handled.Enqueue(message.Url);
            return Task.CompletedTask;
        }
    }
}
