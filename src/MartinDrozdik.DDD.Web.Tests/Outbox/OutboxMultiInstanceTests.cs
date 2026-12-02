using System.Data.Common;
using MartinDrozdik.DDD.Outbox;
using MartinDrozdik.DDD.Testing.Outbox;
using MartinDrozdik.DDD.Web.Outbox;
using MartinDrozdik.DDD.Web.Outbox.Models;
using MartinDrozdik.DDD.Web.Outbox.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace MartinDrozdik.DDD.Web.Tests.Outbox;

/// <summary>
/// Verifies several application instances working on one outbox table at the same time.
/// </summary>
public sealed class OutboxMultiInstanceTests : OutboxInstancesTestBase
{
    [Fact]
    public async Task Two_instances_processing_at_the_same_time_deliver_every_message_exactly_once()
    {
        // Arrange
        var first = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        var second = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        await EnqueueAsync(first, Enumerable.Range(0, 30).Select(i => new InstanceMessage($"message-{i}")));

        // Both poll at once and race to reserve the same rows
        Hooks.OnHandleAsync = static async (_, _) => await Task.Yield();

        // Act
        var results = await Task.WhenAll(
            Task.Run(() => first.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken), TestContext.Current.CancellationToken),
            Task.Run(() => second.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken), TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(30, results.Sum(r => r.Dispatched));
        Assert.Equal(30, results.Sum(r => r.Reserved));
        Assert.Equal(30, Hooks.Handled.Count);
        Assert.Equal(30, Hooks.Handled.Distinct(StringComparer.Ordinal).Count());

        var messages = await GetMessagesAsync(first);
        Assert.All(messages, m => Assert.NotNull(m.ProcessedAt));
        Assert.All(messages, m => Assert.Equal(1, m.Attempts));
    }

    [Fact]
    public async Task Two_instances_polling_at_the_same_time_each_deliver_a_batch_of_their_own()
    {
        // Arrange
        // A backlog of two batches and two instances: scaling out should drain it in one round
        static void Options(OutboxOptions<InstanceDbContext> options) => options.BatchSize = 10;
        var first = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        var second = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        await EnqueueAsync(first, Enumerable.Range(0, 20).Select(i => new InstanceMessage($"message-{i}")));

        // The second instance polls while the first is still delivering its first message
        var secondDispatched = 0;
        var secondHasPolled = false;
        Hooks.OnHandleAsync = async (_, cancellationToken) =>
        {
            if (secondHasPolled)
            {
                return;
            }

            secondHasPolled = true;
            secondDispatched = (await second.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken)).Dispatched;
        };

        // Act
        var firstDispatched = (await first.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken)).Dispatched;

        // Assert
        // The first instance reserved its ten up front, so the second reads past them and takes the other ten
        Assert.Equal(10, firstDispatched);
        Assert.Equal(10, secondDispatched);
        Assert.Equal(20, Hooks.Handled.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task An_instance_does_not_reserve_rows_another_instance_holds()
    {
        // Arrange
        static void Options(OutboxOptions<InstanceDbContext> options) => options.BatchSize = 3;
        var first = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        var second = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        await EnqueueAsync(first, Enumerable.Range(0, 4).Select(i => new InstanceMessage($"message-{i}")));

        // While the first instance delivers its first message, look at the rows and let the second instance poll
        List<OutboxMessage> duringFirstBatch = [];
        OutboxBatchResult? secondResult = null;
        var secondHasPolled = false;
        Hooks.OnHandleAsync = async (_, cancellationToken) =>
        {
            if (secondHasPolled)
            {
                return;
            }

            secondHasPolled = true;
            duringFirstBatch = await GetMessagesAsync(first);
            secondResult = await second.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken);
        };

        // Act
        var firstResult = await first.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // Three rows held by the first run - one claimed, two reserved - and one left free
        var held = duringFirstBatch.Where(m => m.ClaimedBy is not null).ToList();
        Assert.Equal(3, held.Count);
        Assert.Single(held.Select(m => m.ClaimedBy).Distinct());
        Assert.Equal(2, held.Count(m => m.ReservedUntil is not null));
        Assert.Single(duringFirstBatch, m => m.ClaimedBy is null);

        // So the second instance only got the free one
        Assert.NotNull(secondResult);
        Assert.Equal(1, secondResult.Reserved);
        Assert.Equal(1, secondResult.Dispatched);
        Assert.Equal(3, firstResult.Dispatched);
        Assert.Equal(4, Hooks.Handled.Count);
        Assert.Equal(4, Hooks.Handled.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task A_slow_message_lets_the_rest_of_its_batch_expire_to_another_instance()
    {
        // Arrange
        static void Options(OutboxOptions<InstanceDbContext> options)
        {
            options.BatchSize = 3;
            options.ReservationDuration = TimeSpan.FromMinutes(1);
            options.LeaseDuration = TimeSpan.FromMinutes(10);
        }

        var first = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        var second = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        await EnqueueAsync(first, Enumerable.Range(0, 3).Select(i => new InstanceMessage($"message-{i}")));

        // The first message outlasts the reservation of the batch, and the second instance polls meanwhile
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
        var firstResult = await first.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // The slow message is still leased by the first instance, the other two went to the second
        Assert.NotNull(secondResult);
        Assert.Equal(2, secondResult.Reserved);
        Assert.Equal(2, secondResult.Dispatched);
        Assert.Equal(3, firstResult.Reserved);
        Assert.Equal(1, firstResult.Dispatched);

        // Each message delivered once, none attempted twice
        Assert.Equal(3, Hooks.Handled.Count);
        Assert.Equal(3, Hooks.Handled.Distinct(StringComparer.Ordinal).Count());
        var messages = await GetMessagesAsync(first);
        Assert.All(messages, m => Assert.NotNull(m.ProcessedAt));
        Assert.All(messages, m => Assert.Equal(1, m.Attempts));
        Assert.All(messages, m => Assert.Null(m.ReservedUntil));
    }

    [Fact]
    public async Task An_instance_skips_a_message_whose_reservation_expired_even_when_nobody_took_it()
    {
        // Arrange
        // The reservation is a promise to other processors: once it is over, the message is theirs, taken or not
        static void Options(OutboxOptions<InstanceDbContext> options)
        {
            options.BatchSize = 2;
            options.ReservationDuration = TimeSpan.FromMinutes(1);
        }

        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        await EnqueueAsync(instance, [new InstanceMessage("first"), new InstanceMessage("second")]);

        // Whichever message is delivered first outlasts the reservation
        var slowHandled = false;
        Hooks.OnHandleAsync = (_, _) =>
        {
            if (!slowHandled)
            {
                slowHandled = true;
                Time.Advance(TimeSpan.FromMinutes(2));
            }

            return Task.CompletedTask;
        };

        // Act
        var firstRun = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        var skipped = Assert.Single(await GetMessagesAsync(instance), m => m.ProcessedAt is null);
        var secondRun = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // Skipped without an attempt, and released for the next run
        Assert.Equal(2, firstRun.Reserved);
        Assert.Equal(1, firstRun.Dispatched);
        Assert.Equal(0, skipped.Attempts);
        Assert.Null(skipped.ClaimedBy);
        Assert.Null(skipped.ReservedUntil);
        Assert.Null(skipped.ClaimedUntil);

        Assert.Equal(1, secondRun.Dispatched);
        Assert.Equal(2, Hooks.Handled.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(2, Hooks.Handled.Count);
    }

    [Fact]
    public async Task An_instance_with_a_lagging_clock_cannot_claim_a_message_another_instance_already_claimed()
    {
        // Arrange
        // The second instance runs two minutes ahead, so it sees the reservation of the first instance as expired while the first does not.
        // A reservation does not change the concurrency stamp, so both read the same stamp: only the claim decides who delivers.
        static void Options(OutboxOptions<InstanceDbContext> options)
        {
            options.BatchSize = 2;
            options.ReservationDuration = TimeSpan.FromMinutes(1);
        }

        var first = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        var second = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            Options,
            time: new FakeTimeProvider(InitialTime.AddMinutes(2)));
        await EnqueueAsync(first, [new InstanceMessage("first"), new InstanceMessage("second")]);

        // While the first instance delivers its first message, the second takes the other one and delivers it
        string? delivered = null;
        OutboxBatchResult? secondResult = null;
        Hooks.OnHandleAsync = async (text, cancellationToken) =>
        {
            if (delivered is not null)
            {
                return;
            }

            delivered = text;
            secondResult = await second.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken);
        };

        // Act
        var firstResult = await first.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // The first instance still believed in its reservation, tried to claim, and lost to the stamp
        Assert.NotNull(secondResult);
        Assert.Equal(1, secondResult.Dispatched);
        Assert.Equal(1, firstResult.Dispatched);
        Assert.Equal(2, Hooks.Handled.Count);
        Assert.Equal(2, Hooks.Handled.Distinct(StringComparer.Ordinal).Count());

        var messages = await GetMessagesAsync(first);
        Assert.All(messages, m => Assert.NotNull(m.ProcessedAt));
        Assert.All(messages, m => Assert.Equal(1, m.Attempts));
    }

    [Fact]
    public async Task An_instance_with_a_clock_ahead_within_the_tolerance_does_not_take_a_message_whose_lease_still_runs()
    {
        // Arrange
        // The second instance runs two minutes ahead. Four minutes into a five minute lease it reads six,
        // and without the tolerance it would take the message again while the first still delivers it.
        static void Options(OutboxOptions<InstanceDbContext> options)
        {
            options.LeaseDuration = TimeSpan.FromMinutes(5);
            options.ReservationDuration = TimeSpan.FromMinutes(1);
            options.ClockSkewTolerance = TimeSpan.FromMinutes(3);
        }

        var secondTime = new FakeTimeProvider(InitialTime.AddMinutes(2));
        var first = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        var second = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options, time: secondTime);
        await EnqueueAsync(first, [new InstanceMessage("slow")]);

        OutboxBatchResult? secondResult = null;
        Hooks.OnHandleAsync = async (_, cancellationToken) =>
        {
            if (secondResult is not null)
            {
                return;
            }

            Time.Advance(TimeSpan.FromMinutes(4));
            secondTime.Advance(TimeSpan.FromMinutes(4));
            secondResult = await second.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken);
        };

        // Act
        var firstResult = await first.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(secondResult);
        Assert.Equal(0, secondResult.Reserved);
        Assert.Equal(1, firstResult.Dispatched);
        Assert.Equal(["slow"], Hooks.Handled);

        var message = Assert.Single(await GetMessagesAsync(first));
        Assert.NotNull(message.ProcessedAt);
        Assert.Equal(1, message.Attempts);
    }

    [Fact]
    public async Task A_producer_still_removes_a_message_a_worker_reserved_but_has_not_started()
    {
        // Arrange
        // A reservation keeps the concurrency stamp, so a ticket works until the message is claimed
        var producer = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        var worker = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());

        Dictionary<string, OutboxTicket> tickets = [];
        await using (var scope = producer.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>();
            tickets["first"] = outbox.AddOnSave(context, new InstanceMessage("first"));
            tickets["second"] = outbox.AddOnSave(context, new InstanceMessage("second"));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        // While the worker delivers one message, the producer takes back the other one
        bool? removed = null;
        Hooks.OnHandleAsync = async (text, cancellationToken) =>
        {
            if (removed is not null)
            {
                return;
            }

            await using var scope = producer.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>();
            removed = await outbox.RemoveOnSaveAsync(context, tickets[text == "first" ? "second" : "first"], cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        };

        // Act
        var result = await worker.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // The worker had reserved both, lost the claim of the removed one and skipped it
        Assert.True(removed);
        Assert.Equal(2, result.Reserved);
        Assert.Equal(1, result.Dispatched);
        Assert.Single(Hooks.Handled);
        Assert.Single(await GetMessagesAsync(worker));
    }

    [Fact]
    public async Task A_producer_still_postpones_a_message_a_worker_reserved_but_has_not_started()
    {
        // Arrange
        // A reservation keeps the concurrency stamp, so a ticket postpones the message until it is claimed
        var producer = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        var worker = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        Dictionary<string, OutboxTicket> tickets = [];
        tickets["first"] = await EnqueueWithTicketAsync(producer, new InstanceMessage("first"));
        tickets["second"] = await EnqueueWithTicketAsync(producer, new InstanceMessage("second"));

        // While the worker delivers one message, the producer postpones the other one
        var later = InitialTime.AddHours(1);
        OutboxTicket? postponed = null;
        string? postponedText = null;
        Hooks.OnHandleAsync = async (text, cancellationToken) =>
        {
            if (postponedText is not null)
            {
                return;
            }

            postponedText = text == "first" ? "second" : "first";
            await using var scope = producer.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>();
            postponed = await outbox.PostponeOnSaveAsync(context, tickets[postponedText], later, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        };

        // Act
        var result = await worker.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // The worker had read both back, lost the claim of the postponed one and left it untouched
        Assert.NotNull(postponed);
        Assert.Equal(2, result.Reserved);
        Assert.Equal(1, result.Dispatched);
        Assert.Single(Hooks.Handled);

        var waiting = Assert.Single(await GetMessagesAsync(worker), m => m.ProcessedAt is null);
        Assert.Equal(postponed.Value, waiting.ToTicket());
        Assert.Equal(later.UtcDateTime, waiting.AvailableAt);
        Assert.Equal(0, waiting.Attempts);
        Assert.Null(waiting.ClaimedBy);
        Assert.Null(waiting.ReservedUntil);

        // Delivered once its new time comes
        Time.Advance(TimeSpan.FromHours(1));
        var onTime = await worker.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        Assert.Equal(1, onTime.Dispatched);
        Assert.Equal(["first", "second"], Hooks.Handled.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_instance_does_not_reserve_a_message_postponed_after_its_id_was_read()
    {
        // Arrange
        // The producer postpones the message between the worker reading the ids of its batch and reserving them
        var reserving = new ReserveInterceptor();
        var worker = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), interceptor: reserving);
        var producer = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        var ticket = await EnqueueWithTicketAsync(producer, new InstanceMessage("postponed"));

        OutboxTicket? postponed = null;
        reserving.BeforeReserveAsync = async cancellationToken =>
        {
            await using var scope = producer.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>();
            postponed = await outbox.PostponeOnSaveAsync(context, ticket, InitialTime.AddHours(1), cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        };

        // Act
        var result = await worker.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // The reserving update repeats the "due" check, so the message is no longer taken
        Assert.NotNull(postponed);
        Assert.Equal(new OutboxBatchResult(Found: 1, Reserved: 0, Released: 0, Dispatched: 0), result);
        Assert.Empty(Hooks.Handled);

        var message = Assert.Single(await GetMessagesAsync(worker));
        Assert.Null(message.ClaimedBy);
        Assert.Null(message.ReservedUntil);
    }

    [Fact]
    public async Task A_message_postponed_after_a_worker_reserved_it_is_not_delivered_before_its_new_time()
    {
        // Arrange
        // The producer postpones the message after the worker reserved it, before the worker reads its batch back.
        // A reservation keeps the concurrency stamp, so the ticket still postpones the message - and the worker has to respect that.
        var reserving = new ReserveInterceptor();
        var worker = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), interceptor: reserving);
        var producer = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        var ticket = await EnqueueWithTicketAsync(producer, new InstanceMessage("postponed"));

        var later = InitialTime.AddHours(1);
        OutboxTicket? postponed = null;
        reserving.AfterReserveAsync = async cancellationToken =>
        {
            await using var scope = producer.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>();
            postponed = await outbox.PostponeOnSaveAsync(context, ticket, later, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        };

        // Act
        var result = await worker.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // The producer's transaction committed the postponement, so the message waits for its new time
        Assert.NotNull(postponed);
        Assert.Equal(1, result.Reserved);
        Assert.Empty(Hooks.Handled);
        Assert.Equal(0, result.Dispatched);

        var message = Assert.Single(await GetMessagesAsync(worker));
        Assert.Null(message.ProcessedAt);
        Assert.Equal(0, message.Attempts);
        Assert.Equal(later.UtcDateTime, message.AvailableAt);
        Assert.Equal(postponed.Value, message.ToTicket());
        Assert.Null(message.ReservedUntil);
    }

    [Fact]
    public async Task A_message_removed_after_a_worker_reserved_it_is_never_delivered()
    {
        // Arrange
        // The producer takes the message back after the worker reserved it, before the worker reads its batch back
        var reserving = new ReserveInterceptor();
        var worker = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), interceptor: reserving);
        var producer = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        var ticket = await EnqueueWithTicketAsync(producer, new InstanceMessage("removed"));

        bool? removed = null;
        reserving.AfterReserveAsync = async cancellationToken =>
        {
            await using var scope = producer.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>();
            removed = await outbox.RemoveOnSaveAsync(context, ticket, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        };

        // Act
        var result = await worker.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(removed);
        Assert.Equal(new OutboxBatchResult(Found: 1, Reserved: 1, Released: 0, Dispatched: 0), result);
        Assert.Empty(Hooks.Handled);
        Assert.Empty(await GetMessagesAsync(worker));
    }

    [Fact]
    public async Task Several_instances_draining_at_the_same_time_deliver_every_message_exactly_once()
    {
        // Arrange
        // Small batches, so every instance keeps coming back for more and they race over every batch
        static void Options(OutboxOptions<InstanceDbContext> options) => options.BatchSize = 7;
        List<IHost> hosts = [];
        for (var i = 0; i < 4; i++)
        {
            hosts.Add(await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options));
        }

        await EnqueueAsync(hosts[0], Enumerable.Range(0, 100).Select(i => new InstanceMessage($"message-{i}")));
        Hooks.OnHandleAsync = static async (_, _) => await Task.Yield();

        // Act
        await Task.WhenAll(hosts.Select(host => Task.Run(() => RunDispatchIterationAsync(host), TestContext.Current.CancellationToken)));

        // Assert
        Assert.Equal(100, Hooks.Handled.Count);
        Assert.Equal(100, Hooks.Handled.Distinct(StringComparer.Ordinal).Count());

        var messages = await GetMessagesAsync(hosts[0]);
        Assert.All(messages, m => Assert.NotNull(m.ProcessedAt));
        Assert.All(messages, m => Assert.Equal(1, m.Attempts));
        Assert.All(messages, m => Assert.Null(m.ClaimedBy));
        Assert.All(messages, m => Assert.Null(m.ReservedUntil));
    }

    [Fact]
    public async Task An_instance_does_not_reserve_messages_another_instance_claimed_after_they_were_read()
    {
        // Arrange
        // Another instance claims every message between this instance reading the ids of its batch and reserving them
        var reserving = new ReserveInterceptor();
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), interceptor: reserving);
        var rival = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        await EnqueueAsync(instance, Enumerable.Range(0, 3).Select(i => new InstanceMessage($"message-{i}")));

        var rivalClaimId = Guid.CreateVersion7();
        reserving.BeforeReserveAsync = async cancellationToken =>
        {
            await using var scope = rival.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<InstanceDbContext>()
                .Set<OutboxMessage>()
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(m => m.ClaimedBy, rivalClaimId)
                        .SetProperty(m => m.ClaimedUntil, InitialTime.UtcDateTime.AddMinutes(10))
                        .SetProperty(m => m.Attempts, 1)
                        .SetProperty(m => m.ConcurrencyStamp, Guid.CreateVersion7()),
                    cancellationToken);
        };

        // Act
        var result = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // Reserving them anyway would read back the rival's stamp, claim them as well and deliver them a second time
        Assert.Equal(1, reserving.Runs);
        Assert.Equal(new OutboxBatchResult(Found: 3, Reserved: 0, Released: 0, Dispatched: 0), result);
        Assert.Empty(Hooks.Handled);

        var messages = await GetMessagesAsync(instance);
        Assert.All(messages, m => Assert.Equal(rivalClaimId, m.ClaimedBy));
        Assert.All(messages, m => Assert.Null(m.ReservedUntil));
        Assert.All(messages, m => Assert.Equal(1, m.Attempts));

        // The rival moved them on, so a drain asks again rather than stop
        Assert.True(result.MayHaveMore);
    }

    [Fact]
    public async Task A_drain_stops_on_a_row_another_writer_stored_with_a_lowercase_id()
    {
        // Arrange
        // EF Core stores a GUID as uppercase text on SQLite, another writer may not.
        // The candidate query reads the lowercase row, the reserving "Id IN (...)" never matches it.
        var reserving = new ReserveInterceptor();
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), interceptor: reserving);
        await EnqueueAsync(instance, [new InstanceMessage("stuck")]);
        await using (var scope = instance.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<InstanceDbContext>().Database.ExecuteSqlRawAsync(
                """UPDATE "OutboxMessage" SET "Id" = lower("Id")""",
                TestContext.Current.CancellationToken);
        }

        Time.Advance(TimeSpan.FromSeconds(1));
        await EnqueueAsync(instance, [new InstanceMessage("healthy")]);

        // Ends the iteration if the drain spins, so the test fails rather than hangs
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));

        // Act
        await using (var scope = instance.Services.CreateAsyncScope())
        {
            var task = new OutboxDispatchRecurringTask<InstanceDbContext>(scope.ServiceProvider.GetRequiredService<IOutboxProcessor<InstanceDbContext>>());
            await task.RunAsync(deadline.Token);
        }

        // Assert
        // The first batch delivers the healthy message, then three batches in a row find only the stuck one
        Assert.False(deadline.IsCancellationRequested);
        Assert.Equal(4, reserving.Runs);
        Assert.Equal(["healthy"], Hooks.Handled);
    }

    [Fact]
    public async Task A_drain_stops_when_a_batch_releases_every_message_it_found_untouched()
    {
        // Arrange
        // Every reservation has expired before its first message starts, so each batch hands back what it found.
        // Asking again would find the same messages forever
        var reserving = new ReserveInterceptor();
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), interceptor: reserving);
        await EnqueueAsync(instance, Enumerable.Range(0, 3).Select(i => new InstanceMessage($"message-{i}")));

        using var iteration = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        reserving.BeforeReserveAsync = async _ =>
        {
            Time.Advance(TimeSpan.FromMinutes(2));

            // Bounds the test should the drain spin
            if (reserving.Runs > 5)
            {
                await iteration.CancelAsync();
            }
        };

        await using var scope = instance.Services.CreateAsyncScope();
        var task = new OutboxDispatchRecurringTask<InstanceDbContext>(scope.ServiceProvider.GetRequiredService<IOutboxProcessor<InstanceDbContext>>());

        // Act
        await task.RunAsync(iteration.Token);

        // Assert
        Assert.Equal(1, reserving.Runs);
        Assert.Empty(Hooks.Handled);

        var messages = await GetMessagesAsync(instance);
        Assert.All(messages, m => Assert.Null(m.ClaimedBy));
        Assert.All(messages, m => Assert.Null(m.ReservedUntil));
        Assert.All(messages, m => Assert.Equal(0, m.Attempts));
    }

    [Fact]
    public async Task A_worker_that_does_not_know_a_message_type_yet_leaves_it_for_an_instance_that_does()
    {
        // Arrange
        // The producer already ships the new message type. The worker, deployed on its own, does not know it yet.
        static void Options(OutboxOptions<InstanceDbContext> options) => options.RetryDelays = [TimeSpan.FromMinutes(1)];
        var producer = await CreateInstanceAsync(
            static config => config
                .WithMessage<InstanceMessage, InstanceMessageHandler>()
                .WithMessage<NewInstanceMessage, NewInstanceMessageHandler>(),
            Options);
        var worker = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        await EnqueueAsync(producer, [new NewInstanceMessage("new")]);

        // Act
        // The old worker keeps polling for as long as its new version takes to roll out
        for (var poll = 0; poll < 5; poll++)
        {
            await worker.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
            Time.Advance(TimeSpan.FromMinutes(1));
        }

        // Then an instance that knows the type polls
        var delivered = (await producer.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken)).Dispatched;

        // Assert
        // The old worker never claimed it, so no retry was burnt on a message it can never deliver
        Assert.Equal(1, delivered);
        Assert.Equal(["new:new"], Hooks.Handled);

        var message = Assert.Single(await GetMessagesAsync(producer));
        Assert.Equal(1, message.Attempts);
    }

    [Fact]
    public async Task A_delivery_that_outlives_its_lease_is_recorded_even_after_another_processor_retook_the_message()
    {
        // Arrange
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            static options =>
            {
                options.LeaseDuration = TimeSpan.FromMinutes(1);

                // A retry left, so the other processor attempts the message instead of dead-lettering it as abandoned
                options.RetryDelays = [TimeSpan.FromMinutes(1)];
            });
        await EnqueueAsync(instance, [new InstanceMessage("slow")]);

        var attempts = 0;
        Hooks.OnHandleAsync = async (_, cancellationToken) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                // The first delivery is slow, its lease runs out, and another processor retakes the message - and fails it
                Time.Advance(TimeSpan.FromMinutes(2));
                await instance.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken);

                // ...but the first delivery then succeeds
                return;
            }

            throw new InvalidOperationException("The second delivery failed.");
        };

        // Act
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // The message was delivered, so it must not end up dead-lettered (or retried and delivered yet again)
        Assert.Equal(2, attempts);
        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.NotNull(message.ProcessedAt);
        Assert.Null(message.FailedAt);
        Assert.Null(message.LastError);

        // Attempts counts the attempts started, not the one that delivered
        Assert.Equal(2, message.Attempts);

        // A lease shorter than the delivery is worth a warning: the message may have been delivered twice
        Assert.Single(Logger.AtLeast(LogLevel.Warning), e => e.Message.Contains("after its lease", StringComparison.Ordinal));

        // The retry the failed attempt scheduled is gone with it
        Time.Advance(TimeSpan.FromMinutes(5));
        var later = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        Assert.Equal(0, later.Found);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task A_delivery_that_outlives_its_lease_clears_the_dead_letter_of_its_abandoned_attempt()
    {
        // Arrange
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            static options =>
            {
                options.LeaseDuration = TimeSpan.FromMinutes(1);
                options.RetryDelays = [];
            });
        await EnqueueAsync(instance, [new InstanceMessage("slow")]);

        var attempts = 0;
        Hooks.OnHandleAsync = async (_, cancellationToken) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                // No retry left, so the next run takes the expired lease for an abandoned attempt and dead-letters the message
                Time.Advance(TimeSpan.FromMinutes(2));
                await instance.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken);
            }
        };

        // Act
        var result = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // The attempt was not abandoned after all, it was only slow
        Assert.Equal(1, attempts);
        Assert.Equal(1, result.Dispatched);

        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.NotNull(message.ProcessedAt);
        Assert.Null(message.FailedAt);
        Assert.Null(message.LastError);
    }

    [Fact]
    public async Task A_dead_letter_re_driven_while_its_abandoned_attempt_runs_is_marked_processed_by_that_attempt()
    {
        // Arrange
        // OutboxDiagram.md says to re-drive only after the earlier attempts have ended (24.). This is why:
        // waiting the lease out bounds nothing, the slow attempt returns later and its success lands on the re-driven row
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            static options =>
            {
                options.LeaseDuration = TimeSpan.FromMinutes(1);
                options.RetryDelays = [];
            });
        await EnqueueAsync(instance, [new InstanceMessage("slow")]);

        var attempts = 0;
        Hooks.OnHandleAsync = async (_, cancellationToken) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                // The next run dead-letters the abandoned attempt, then the dead letter is re-driven past the lease
                Time.Advance(TimeSpan.FromMinutes(2));
                await instance.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken);
                await ReDriveAsync(instance, cancellationToken);
                Time.Advance(TimeSpan.FromMinutes(2));
            }
        };

        // Act
        await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        var afterReDrive = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        // The re-drive is used up by the slow attempt: the row is processed and the new delivery never happens
        Assert.Equal(1, attempts);
        Assert.Equal(0, afterReDrive.Dispatched);
        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.NotNull(message.ProcessedAt);
        Assert.Equal(0, message.Attempts);
    }

    [Fact]
    public async Task A_delivery_that_outlives_its_lease_rejects_the_failure_of_the_attempt_that_retook_the_message()
    {
        // Arrange
        static void Options(OutboxOptions<InstanceDbContext> options)
        {
            options.LeaseDuration = TimeSpan.FromMinutes(1);
            options.RetryDelays = [TimeSpan.FromMinutes(1)];
        }

        var first = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        var second = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        await EnqueueAsync(first, [new InstanceMessage("slow")]);

        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<OutboxBatchResult>? secondRun = null;
        var attempts = 0;
        Hooks.OnHandleAsync = async (_, cancellationToken) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                // The first delivery is slow, its lease runs out, and the second instance retakes the message
                Time.Advance(TimeSpan.FromMinutes(2));
                secondRun = Task.Run(() => second.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken), cancellationToken);
                await secondStarted.Task.WaitAsync(cancellationToken);

                // ...and the first delivery succeeds while the second is still running
                return;
            }

            secondStarted.SetResult();
            await secondReleased.Task.WaitAsync(cancellationToken);
            throw new InvalidOperationException("The second delivery failed.");
        };

        // Act
        var firstResult = await first.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        secondReleased.SetResult();
        var secondResult = await secondRun!;

        // Assert
        // The failure came after the recorded delivery, so it neither schedules a retry nor dead-letters the message
        Assert.Equal(1, firstResult.Dispatched);
        Assert.Equal(0, secondResult.Dispatched);

        var message = Assert.Single(await GetMessagesAsync(first));
        Assert.Equal(InitialTime.UtcDateTime.AddMinutes(2), message.ProcessedAt);
        Assert.Null(message.FailedAt);
        Assert.Null(message.LastError);
        Assert.Null(message.ClaimedBy);
        Assert.Null(message.ClaimedUntil);
        Assert.Null(message.ReservedUntil);
    }

    [Fact]
    public async Task A_failure_rejected_after_a_late_success_is_not_logged_as_a_dead_letter()
    {
        // Arrange
        // As above: the second instance retakes the message on its last attempt, and that attempt fails after the late success was recorded
        static void Options(OutboxOptions<InstanceDbContext> options)
        {
            options.LeaseDuration = TimeSpan.FromMinutes(1);
            options.RetryDelays = [TimeSpan.FromMinutes(1)];
        }

        var first = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        var second = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        await EnqueueAsync(first, [new InstanceMessage("slow")]);

        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<OutboxBatchResult>? secondRun = null;
        var attempts = 0;
        Hooks.OnHandleAsync = async (_, cancellationToken) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                Time.Advance(TimeSpan.FromMinutes(2));
                secondRun = Task.Run(() => second.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken), cancellationToken);
                await secondStarted.Task.WaitAsync(cancellationToken);
                return;
            }

            secondStarted.SetResult();
            await secondReleased.Task.WaitAsync(cancellationToken);
            throw new InvalidOperationException("The second delivery failed.");
        };

        // Act
        await first.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        secondReleased.SetResult();
        await secondRun!;

        // Assert
        // The message is delivered. An error saying it was dead-lettered would page someone for nothing.
        Assert.NotNull(Assert.Single(await GetMessagesAsync(first)).ProcessedAt);
        Assert.DoesNotContain(Logger.AtLeast(LogLevel.Warning), e => e.Message.Contains("dead-lettered", StringComparison.Ordinal));
        Assert.DoesNotContain(Logger.AtLeast(LogLevel.Warning), e => e.Message.Contains("will be retried", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_delivery_that_outlives_its_lease_keeps_the_delivery_another_processor_recorded_first()
    {
        // Arrange
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            static options => options.LeaseDuration = TimeSpan.FromMinutes(1));
        await EnqueueAsync(instance, [new InstanceMessage("slow")]);

        var attempts = 0;
        OutboxBatchResult? retakenResult = null;
        Hooks.OnHandleAsync = async (_, cancellationToken) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                // Another processor retakes the message and delivers it before the slow first delivery finishes
                Time.Advance(TimeSpan.FromMinutes(2));
                retakenResult = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken);
                Time.Advance(TimeSpan.FromMinutes(1));
            }
        };

        // Act
        var result = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, attempts);
        Assert.Equal(1, retakenResult?.Dispatched);
        Assert.Equal(0, result.Dispatched);

        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.Equal(InitialTime.UtcDateTime.AddMinutes(2), message.ProcessedAt);
        Assert.DoesNotContain(Logger.AtLeast(LogLevel.Warning), e => e.Message.Contains("after its lease", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_delivery_whose_message_was_deleted_meanwhile_records_nothing()
    {
        // Arrange
        var instance = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>());
        await EnqueueAsync(instance, [new InstanceMessage("deleted")]);

        Hooks.OnHandleAsync = async (_, cancellationToken) =>
        {
            // F.e. cleaned up by hand while it was being delivered
            await using var scope = instance.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<InstanceDbContext>()
                .Set<OutboxMessage>()
                .ExecuteDeleteAsync(cancellationToken);
        };

        // Act
        var result = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, result.Dispatched);
        Assert.Empty(await GetMessagesAsync(instance));
    }

    [Fact]
    public async Task A_delivery_that_outlives_its_lease_is_recorded_even_when_its_run_is_cancelled_meanwhile()
    {
        // Arrange
        var instance = await CreateInstanceAsync(
            static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(),
            static options =>
            {
                options.LeaseDuration = TimeSpan.FromMinutes(1);
                options.RetryDelays = [TimeSpan.FromMinutes(1)];
            });
        await EnqueueAsync(instance, [new InstanceMessage("slow")]);

        using var run = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var attempts = 0;
        Hooks.OnHandleAsync = async (_, _) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                // Another processor retakes the message and fails it, then the slow run is cancelled (shutdown, Timeout)
                Time.Advance(TimeSpan.FromMinutes(2));
                await instance.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
                await run.CancelAsync();
                return;
            }

            throw new InvalidOperationException("The second delivery failed.");
        };

        // Act
        var result = await instance.Services.ProcessOutboxAsync<InstanceDbContext>(run.Token);

        // Assert
        // The handler already returned, so the delivery is recorded rather than lost to the cancellation
        Assert.Equal(1, result.Dispatched);
        var message = Assert.Single(await GetMessagesAsync(instance));
        Assert.NotNull(message.ProcessedAt);
        Assert.Null(message.LastError);
    }

    [Fact]
    public async Task A_run_that_reserved_a_message_during_its_slow_delivery_does_not_deliver_it_again()
    {
        // Arrange
        // The first instance only knows the slow message, the second one also an older message it handles first
        static void Options(OutboxOptions<InstanceDbContext> options) => options.LeaseDuration = TimeSpan.FromMinutes(1);
        var first = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        var second = await CreateInstanceAsync(
            static config => config
                .WithMessage<InstanceMessage, InstanceMessageHandler>()
                .WithMessage<NewInstanceMessage, NewInstanceMessageHandler>(),
            Options);
        await EnqueueAsync(second, [new NewInstanceMessage("older")]);
        await EnqueueAsync(first, [new InstanceMessage("slow")]);

        var secondBusy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<OutboxBatchResult>? secondRun = null;
        Hooks.OnHandleAsync = async (text, cancellationToken) =>
        {
            switch (text)
            {
                case "slow":
                    // The lease runs out, and the second instance reserves the slow message behind the older one
                    Time.Advance(TimeSpan.FromMinutes(2));
                    secondRun = Task.Run(() => second.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken), cancellationToken);
                    await secondBusy.Task.WaitAsync(cancellationToken);
                    return;

                case "new:older":
                    secondBusy.SetResult();
                    await secondReleased.Task.WaitAsync(cancellationToken);
                    return;
            }
        };

        // Act
        // A reservation leaves the stamp alone, so the slow delivery is recorded as usual - and its new stamp turns the reservation away
        var firstResult = await first.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        secondReleased.SetResult();
        var secondResult = await secondRun!;

        // Assert
        Assert.Equal(1, firstResult.Dispatched);
        Assert.Equal(2, secondResult.Reserved);
        Assert.Equal(1, secondResult.Dispatched);
        Assert.Equal(["slow", "new:older"], Hooks.Handled);

        var slow = Assert.Single(await GetMessagesAsync(first), m => m.MessageType.Key == InstanceMessage.MessageType.Key);
        Assert.NotNull(slow.ProcessedAt);
        Assert.Equal(1, slow.Attempts);
        Assert.Empty(Logger.AtLeast(LogLevel.Warning));

        // The reservation of the second run goes with the delivery, it does not linger on the row
        Assert.Null(slow.ClaimedBy);
        Assert.Null(slow.ReservedUntil);
    }

    [Fact]
    public async Task A_retry_recorded_while_another_run_reserved_the_message_is_due_after_its_own_delay()
    {
        // Arrange
        // The first instance only knows the slow message, the second one also an older message it handles first
        static void Options(OutboxOptions<InstanceDbContext> options)
        {
            options.LeaseDuration = TimeSpan.FromMinutes(1);
            options.ReservationDuration = TimeSpan.FromMinutes(1);
            options.RetryDelays = [TimeSpan.FromSeconds(10)];
        }

        var first = await CreateInstanceAsync(static config => config.WithMessage<InstanceMessage, InstanceMessageHandler>(), Options);
        var second = await CreateInstanceAsync(
            static config => config
                .WithMessage<InstanceMessage, InstanceMessageHandler>()
                .WithMessage<NewInstanceMessage, NewInstanceMessageHandler>(),
            Options);
        await EnqueueAsync(second, [new NewInstanceMessage("older")]);
        await EnqueueAsync(first, [new InstanceMessage("slow")]);

        var secondBusy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<OutboxBatchResult>? secondRun = null;
        var slowAttempts = 0;
        Hooks.OnHandleAsync = async (text, cancellationToken) =>
        {
            switch (text)
            {
                case "slow" when Interlocked.Increment(ref slowAttempts) == 1:
                    // The lease runs out, the second instance reserves the slow message behind the older one, and then the slow delivery fails
                    Time.Advance(TimeSpan.FromMinutes(2));
                    secondRun = Task.Run(() => second.Services.ProcessOutboxAsync<InstanceDbContext>(cancellationToken), cancellationToken);
                    await secondBusy.Task.WaitAsync(cancellationToken);
                    throw new InvalidOperationException("The slow delivery failed.");

                case "new:older":
                    secondBusy.SetResult();
                    await secondReleased.Task.WaitAsync(cancellationToken);
                    return;
            }
        };

        await first.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);
        secondReleased.SetResult();
        await secondRun!;

        // Act
        // The retry delay has passed, the reservation of the second run has not
        Time.Advance(TimeSpan.FromSeconds(10));
        var retry = await first.Services.ProcessOutboxAsync<InstanceDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, retry.Dispatched);
        Assert.Equal(2, slowAttempts);
    }

    /// <summary>
    /// Re-drives every dead letter the way OutboxDiagram.md describes (24.).
    /// </summary>
    /// <param name="instance">The instance to update through.</param>
    /// <param name="cancellationToken">Cancellation token of the test.</param>
    /// <returns>A <see cref="Task"/> that completes once the rows are updated.</returns>
    private static async Task ReDriveAsync(IHost instance, CancellationToken cancellationToken)
    {
        await using var scope = instance.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InstanceDbContext>()
            .Set<OutboxMessage>()
            .Where(m => m.FailedAt != null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(m => m.FailedAt, (DateTime?)null)
                    .SetProperty(m => m.LastError, (string?)null)
                    .SetProperty(m => m.Attempts, 0)
                    .SetProperty(m => m.ConcurrencyStamp, Guid.CreateVersion7()),
                cancellationToken);
    }

    /// <summary>
    /// Runs <see cref="BeforeReserveAsync"/> right before the processor executes the update that reserves its batch,
    /// and <see cref="AfterReserveAsync"/> right after it, before the processor reads the batch back.
    /// </summary>
    private sealed class ReserveInterceptor : DbCommandInterceptor
    {
        public Func<CancellationToken, Task> BeforeReserveAsync { get; set; } = static _ => Task.CompletedTask;

        public Func<CancellationToken, Task> AfterReserveAsync { get; set; } = static _ => Task.CompletedTask;

        public int Runs { get; private set; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (IsReservation(command))
            {
                Runs++;
                await BeforeReserveAsync(cancellationToken);
            }

            return result;
        }

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            if (IsReservation(command))
            {
                await AfterReserveAsync(cancellationToken);
            }

            return result;
        }

        // Only the reservation sets ReservedUntil to a value and filters by AvailableAt
        private static bool IsReservation(DbCommand command)
            => command.CommandText.Contains("\"ReservedUntil\" = @", StringComparison.Ordinal) &&
               command.CommandText.Contains("\"AvailableAt\" <=", StringComparison.Ordinal);
    }

    private sealed record NewInstanceMessage(string Text) : IOutboxMessage
    {
        public static OutboxMessageType MessageType => "instance.new-message.v1";
    }

    private sealed class NewInstanceMessageHandler(InstanceHandlerHooks hooks) : IOutboxMessageHandler<NewInstanceMessage>
    {
        public async Task HandleAsync(NewInstanceMessage message, CancellationToken cancellationToken)
        {
            hooks.Handled.Enqueue($"new:{message.Text}");
            await hooks.OnHandleAsync($"new:{message.Text}", cancellationToken);
        }
    }
}
