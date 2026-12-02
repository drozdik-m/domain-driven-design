using MartinDrozdik.DDD.Outbox;
using MartinDrozdik.DDD.Testing.Outbox;
using MartinDrozdik.DDD.Web.Outbox.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MartinDrozdik.DDD.Web.Tests.Outbox;

/// <summary>
/// Verifies what happens to a message that was already delivered or dead-lettered: it can be neither removed nor postponed by a stale ticket, and a dead letter can be re-driven.
/// </summary>
/// <remarks>
/// Runs on <see cref="OutboxInstancesTestBase"/>, whose context is registered without detailed errors, as in production.
/// </remarks>
public sealed class OutboxSettledMessageTests : OutboxInstancesTestBase
{
    [Fact]
    public async Task Removing_a_message_on_save_reports_false_once_it_was_delivered_after_the_caller_saved_it()
    {
        // Arrange
        // The caller saved the message and still tracks it when a processor delivers it
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        await using var scope = instance.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>();
        var ticket = outbox.AddOnSave(context, new InstanceMessage("delivered"));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Act
        var removed = await outbox.RemoveOnSaveAsync(context, ticket, TestContext.Current.CancellationToken);
        var save = await RecordAsync(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        // Assert
        // The ticket is stale since the claim, so the removal is refused up front instead of failing the caller's save
        Assert.False(removed);
        Assert.Null(save);
        Assert.NotNull(Assert.Single(await GetMessagesAsync(instance)).ProcessedAt);
    }

    [Fact]
    public async Task Postponing_a_message_on_save_reports_null_once_it_was_delivered_after_the_caller_saved_it()
    {
        // Arrange
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        await using var scope = instance.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>();
        var ticket = outbox.AddOnSave(context, new InstanceMessage("delivered"));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Act
        var postponed = await outbox.PostponeOnSaveAsync(context, ticket, InitialTime.AddHours(1), TestContext.Current.CancellationToken);
        var save = await RecordAsync(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Null(postponed);
        Assert.Null(save);
    }

    [Fact]
    public async Task Postponing_a_dead_letter_by_its_own_ticket_on_save_reports_null_and_leaves_it_as_it_was()
    {
        // Arrange
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            static options => options.RetryDelays = []);
        await EnqueueAsync(instance, [new InstanceMessage("poison")]);
        Hooks.OnHandleAsync = static (_, _) => throw new InvalidOperationException("Boom");
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        var deadLetter = Assert.Single(await GetMessagesAsync(instance));
        Assert.NotNull(deadLetter.FailedAt);

        // Act
        OutboxTicket? postponed;
        await using (var scope = instance.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
            postponed = await scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>()
                .PostponeOnSaveAsync(context, deadLetter.ToTicket(), InitialTime.AddHours(1), TestContext.Current.CancellationToken);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        // Assert
        Assert.Null(postponed);
        var stored = Assert.Single(await GetMessagesAsync(instance));
        Assert.Equal(deadLetter.AvailableAt, stored.AvailableAt);
        Assert.Equal(deadLetter.ConcurrencyStamp, stored.ConcurrencyStamp);
    }

    [Fact]
    public async Task A_dead_letter_redriven_as_documented_is_delivered_again()
    {
        // Arrange
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            static options => options.RetryDelays = []);
        await EnqueueAsync(instance, [new InstanceMessage("poison")]);
        var failing = true;
        Hooks.OnHandleAsync = (_, _) => failing ? throw new InvalidOperationException("Boom") : Task.CompletedTask;
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        Assert.NotNull(Assert.Single(await GetMessagesAsync(instance)).FailedAt);

        // Act
        // The cause is fixed, then the row is re-driven as OutboxDiagram.md describes (24.)
        // The one attempt recorded its failure, so nothing can return late
        failing = false;
        await using (var scope = instance.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<InstanceDbContext>()
                .Set<OutboxMessage>()
                .Where(m => m.FailedAt != null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(m => m.FailedAt, (DateTime?)null)
                        .SetProperty(m => m.LastError, (string?)null)
                        .SetProperty(m => m.Attempts, 0)
                        .SetProperty(m => m.ConcurrencyStamp, Guid.CreateVersion7()),
                    TestContext.Current.CancellationToken);
        }

        var result = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, result.Dispatched);
        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.NotNull(message.ProcessedAt);
        Assert.Null(message.FailedAt);
        Assert.Equal(1, message.Attempts);
    }
}
