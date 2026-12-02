using MartinDrozdik.DDD.Outbox;
using MartinDrozdik.DDD.Testing.Outbox;
using Microsoft.Extensions.Logging;

namespace MartinDrozdik.DDD.Web.Tests.Outbox;

/// <summary>
/// Verifies what the outcome of a delivery is decided by: the handler, not the scope it was resolved from.
/// </summary>
public sealed class OutboxHandlerScopeTests : OutboxInstancesTestBase
{
    [Fact]
    public async Task A_message_whose_handler_returned_is_not_delivered_again_when_its_scope_fails_to_dispose()
    {
        // Arrange
        // The side effect happened; a scoped service failing in DisposeAsync afterwards must not repeat it
        var instance = await CreateInstanceAsync(static config => config.WithMessage<DisposalMessage, DisposalMessageHandler>());
        await EnqueueAsync(instance, [new DisposalMessage("only-once")]);

        // Act
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        Time.Advance(TimeSpan.FromHours(1));
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Single(Hooks.Handled);
        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.NotNull(message.ProcessedAt);
    }

    [Fact]
    public async Task A_delivered_message_with_no_retry_left_is_not_dead_lettered_when_its_scope_fails_to_dispose()
    {
        // Arrange
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<DisposalMessage, DisposalMessageHandler>(),
            static options => options.RetryDelays = []);
        await EnqueueAsync(instance, [new DisposalMessage("last-attempt")]);

        // Act
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.NotNull(message.ProcessedAt);
        Assert.Null(message.FailedAt);
        Assert.Null(message.LastError);
    }

    [Fact]
    public async Task A_scope_that_fails_to_dispose_is_logged_as_a_warning_naming_the_message()
    {
        // Arrange
        var instance = await CreateInstanceAsync(static config => config.WithMessage<DisposalMessage, DisposalMessageHandler>());
        await EnqueueAsync(instance, [new DisposalMessage("logged")]);

        // Act
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        var message = Assert.Single(await GetMessagesAsync(instance));
        var warning = Assert.Single(Logger.At(LogLevel.Warning));
        Assert.IsType<InvalidOperationException>(warning.Exception);
        Assert.Contains(message.Id.ToString(), warning.Message, StringComparison.Ordinal);
        Assert.Contains("failed to dispose", warning.Message, StringComparison.Ordinal);
        Assert.Empty(Logger.At(LogLevel.Error));
    }

    [Fact]
    public async Task A_handler_that_failed_is_retried_with_its_own_error_when_its_scope_also_fails_to_dispose()
    {
        // Arrange
        var instance = await CreateInstanceAsync(static config => config.WithMessage<FailingDisposalMessage, FailingDisposalMessageHandler>());
        await EnqueueAsync(instance, [new FailingDisposalMessage("fails")]);

        // Act
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.Null(message.ProcessedAt);
        Assert.Null(message.FailedAt);
        Assert.Equal(1, message.Attempts);
        Assert.Contains("The handler failed.", message.LastError, StringComparison.Ordinal);
        Assert.DoesNotContain("dispose", message.LastError, StringComparison.Ordinal);
    }

    private sealed record DisposalMessage(string Text) : IOutboxMessage
    {
        public static OutboxMessageType MessageType => "scope.disposal.v1";
    }

    private sealed class DisposalMessageHandler(InstanceHandlerHooks hooks) : IOutboxMessageHandler<DisposalMessage>, IAsyncDisposable
    {
        public Task HandleAsync(DisposalMessage message, CancellationToken cancellationToken)
        {
            hooks.Handled.Enqueue(message.Text);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => throw new InvalidOperationException("The scope failed to dispose after the handler returned.");
    }

    private sealed record FailingDisposalMessage(string Text) : IOutboxMessage
    {
        public static OutboxMessageType MessageType => "scope.failing-disposal.v1";
    }

    private sealed class FailingDisposalMessageHandler : IOutboxMessageHandler<FailingDisposalMessage>, IAsyncDisposable
    {
        public Task HandleAsync(FailingDisposalMessage message, CancellationToken cancellationToken)
            => throw new InvalidOperationException("The handler failed.");

        public ValueTask DisposeAsync() => throw new InvalidOperationException("The scope failed to dispose after the handler threw.");
    }
}
