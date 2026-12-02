using MartinDrozdik.DDD.Outbox;
using MartinDrozdik.DDD.Testing.Outbox;
using MartinDrozdik.DDD.Web.Outbox;
using MartinDrozdik.DDD.Web.Outbox.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MartinDrozdik.DDD.Web.Tests.Outbox;

/// <summary>
/// Verifies that the outbox works on a context that does not track queries or detect changes by default, two common performance settings.
/// </summary>
/// <remarks>
/// Runs on <see cref="OutboxInstancesTestBase"/>, whose context is registered without detailed errors, as in production.
/// </remarks>
public sealed class OutboxContextSettingsTests : OutboxInstancesTestBase
{
    [Fact]
    public async Task A_context_that_does_not_track_queries_by_default_still_records_every_delivery()
    {
        // Arrange
        // A common setting of read-heavy applications, applied to the context the processor borrows
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            configureContext: static options => options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        await EnqueueAsync(instance, [new InstanceMessage("once")]);

        // Act
        var first = await RecordAsync(() => instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken));
        var second = await RecordAsync(() => instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken));

        // Assert
        Assert.Null(first);
        Assert.Null(second);
        Assert.Equal(["once"], Hooks.Handled);

        await using var scope = instance.Services.CreateAsyncScope();
        var message = await scope.ServiceProvider.GetRequiredService<InstanceDbContext>()
            .Set<OutboxMessage>()
            .SingleAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(message.ProcessedAt);
        Assert.Equal(1, message.Attempts);
    }

    [Fact]
    public async Task A_context_that_does_not_track_queries_by_default_records_the_deliveries_of_a_batch_read_row_by_row()
    {
        // Arrange
        // The unreadable row sends the batch down the row by row fallback, which must track what it reads as well
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            configureContext: static options => options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        await EnqueueAsync(instance, [new InstanceMessage("before")]);
        Time.Advance(TimeSpan.FromSeconds(1));
        var unreadableId = await AddRawRowAsync(instance, InstanceMessage.MessageType.Key, " ", Time.GetUtcNow().UtcDateTime);
        Time.Advance(TimeSpan.FromSeconds(1));
        await EnqueueAsync(instance, [new InstanceMessage("after")]);

        // Act
        var first = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        var second = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, first.Dispatched);
        Assert.Equal(0, second.Dispatched);
        Assert.Equal(["before", "after"], Hooks.Handled);

        await using var scope = instance.Services.CreateAsyncScope();
        var delivered = await scope.ServiceProvider.GetRequiredService<InstanceDbContext>()
            .Set<OutboxMessage>()
            .Where(m => m.Id != unreadableId)
            .Select(m => new { m.ProcessedAt, m.Attempts })
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, delivered.Count);
        Assert.All(delivered, message =>
        {
            Assert.NotNull(message.ProcessedAt);
            Assert.Equal(1, message.Attempts);
        });
    }

    [Fact]
    public async Task A_context_that_does_not_track_queries_by_default_keeps_a_message_in_delivery_from_other_instances()
    {
        // Arrange
        // The delivery takes two minutes: past the one minute reservation, well within the five minute lease
        static void NoTracking(DbContextOptionsBuilder options) => options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        var first = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), configureContext: NoTracking);
        var second = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), configureContext: NoTracking);
        await EnqueueAsync(first, [new InstanceMessage("slow")]);

        OutboxBatchResult? secondResult = null;
        var secondHasPolled = false;
        Hooks.OnHandleAsync = async (_, cancellationToken) =>
        {
            if (secondHasPolled)
            {
                return;
            }

            secondHasPolled = true;
            Time.Advance(TimeSpan.FromMinutes(2));
            secondResult = await second.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken);
        };

        // Act
        await first.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // The claim holds the message for the lease, so the second instance must find nothing to deliver
        Assert.NotNull(secondResult);
        Assert.Equal(0, secondResult.Dispatched);
        Assert.Equal(["slow"], Hooks.Handled);
    }

    [Fact]
    public async Task Removing_a_message_on_save_works_on_a_context_that_does_not_track_queries_by_default()
    {
        // Arrange
        // Blob storage takes back the grace removal of every upload this way
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            configureContext: static options => options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        var ticket = await EnqueueWithTicketAsync(instance, new InstanceMessage("taken back"));

        // Act
        bool removed;
        await using (var scope = instance.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
            removed = await scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>().RemoveOnSaveAsync(context, ticket, TestContext.Current.CancellationToken);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        // Assert
        Assert.True(removed);
        Assert.Empty(await GetMessagesAsync(instance));
    }

    [Fact]
    public async Task Postponing_a_message_on_save_works_on_a_context_that_does_not_track_queries_by_default()
    {
        // Arrange
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            configureContext: static options => options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        var ticket = await EnqueueWithTicketAsync(instance, new InstanceMessage("later"));
        var later = InitialTime.AddHours(1);

        // Act
        OutboxTicket? postponed;
        await using (var scope = instance.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
            postponed = await scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>().PostponeOnSaveAsync(context, ticket, later, TestContext.Current.CancellationToken);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        // Assert
        Assert.NotNull(postponed);
        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.Equal(later.UtcDateTime, message.AvailableAt);
        Assert.Equal(postponed.Value, message.ToTicket());
    }

    [Fact]
    public async Task A_context_that_does_not_detect_changes_automatically_still_records_every_delivery()
    {
        // Arrange
        // ChangeTracker.AutoDetectChangesEnabled = false, a common performance setting
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), detectChangesAutomatically: false);
        await EnqueueAsync(instance, [new InstanceMessage("once")]);

        // Act
        var first = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        var second = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, first.Dispatched);
        Assert.Equal(0, second.Found);
        Assert.Equal(["once"], Hooks.Handled);

        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.NotNull(message.ProcessedAt);
        Assert.Equal(1, message.Attempts);
    }

    [Fact]
    public async Task A_drain_over_a_context_that_does_not_detect_changes_automatically_delivers_a_message_once()
    {
        // Arrange
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), detectChangesAutomatically: false);
        await EnqueueAsync(instance, [new InstanceMessage("once")]);

        // Bounds the test should the drain deliver the message again and again
        using var iteration = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Hooks.OnHandleAsync = async (_, _) =>
        {
            if (Hooks.Handled.Count >= 5)
            {
                await iteration.CancelAsync();
            }
        };

        // Act
        await using (var scope = instance.Services.CreateAsyncScope())
        {
            var task = new OutboxDispatchRecurringTask<InstanceDbContext>(scope.ServiceProvider.GetRequiredService<IOutboxProcessor<InstanceDbContext>>());
            await RecordAsync(() => task.RunAsync(iteration.Token));
        }

        // Assert
        Assert.Equal(["once"], Hooks.Handled);
    }

    [Fact]
    public async Task A_context_that_does_not_detect_changes_automatically_records_a_failed_delivery_as_a_retry()
    {
        // Arrange
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), detectChangesAutomatically: false);
        await EnqueueAsync(instance, [new InstanceMessage("failing")]);
        Hooks.OnHandleAsync = static (_, _) => throw new InvalidOperationException("Boom");

        // Act
        var first = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        var second = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, first.Dispatched);
        Assert.Equal(0, second.Found);
        Assert.Equal(["failing"], Hooks.Handled);

        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.Null(message.ProcessedAt);
        Assert.Equal(1, message.Attempts);
        Assert.Contains("Boom", message.LastError, StringComparison.Ordinal);
        Assert.True(message.AvailableAt > Time.GetUtcNow().UtcDateTime);
    }
}
