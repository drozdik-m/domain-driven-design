using System.Collections.Concurrent;
using MartinDrozdik.DDD.Outbox;
using MartinDrozdik.DDD.Testing.Logging;
using MartinDrozdik.DDD.Web.Outbox;
using MartinDrozdik.DDD.Web.Outbox.Models;
using MartinDrozdik.DDD.Web.Outbox.Options;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace MartinDrozdik.DDD.Web.Tests.Outbox;

/// <summary>
/// Runs several application instances over one outbox table.
/// </summary>
/// <remarks>
/// Every instance is a plain host of its own, with its own container and registry, over one shared SQLite file.
/// Its context is registered the way production registers it: without <see cref="DbContextOptionsBuilder.EnableDetailedErrors(bool)"/>,
/// which the Testing environment of the test application turns on.
/// The clock, the log and the record of handled messages are shared, so a test can drive and observe all instances.
/// </remarks>
public abstract class OutboxInstancesTestBase : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"{Guid.CreateVersion7():N}_outbox_instances.db");
    private readonly List<IHost> _instances = [];

    /// <summary>
    /// Gets the time the shared clock starts at.
    /// </summary>
    protected static DateTimeOffset InitialTime { get; } = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Gets the clock every instance uses unless it is given one of its own.
    /// </summary>
    protected FakeTimeProvider Time { get; } = new(InitialTime);

    /// <summary>
    /// Gets the record of handled messages, shared by the handlers of every instance.
    /// </summary>
    protected InstanceHandlerHooks Hooks { get; } = new();

    /// <summary>
    /// Gets the log of every instance.
    /// </summary>
    protected TestLogger Logger { get; } = new();

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Enqueues messages through an instance and commits them in one save.
    /// </summary>
    /// <typeparam name="TMessage">The type of the messages.</typeparam>
    /// <param name="instance">The instance to enqueue through.</param>
    /// <param name="messages">The messages to enqueue.</param>
    /// <returns>A task that completes once the messages are committed.</returns>
    protected static async Task EnqueueAsync<TMessage>(IHost instance, IEnumerable<TMessage> messages)
        where TMessage : IOutboxMessage
    {
        await using var scope = instance.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>();
        foreach (var message in messages)
        {
            outbox.AddOnSave(context, message);
        }

        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Enqueues a message through an instance and commits it.
    /// </summary>
    /// <typeparam name="TMessage">The type of the message.</typeparam>
    /// <param name="instance">The instance to enqueue through.</param>
    /// <param name="message">The message to enqueue.</param>
    /// <returns>The ticket of the committed message.</returns>
    protected static async Task<OutboxTicket> EnqueueWithTicketAsync<TMessage>(IHost instance, TMessage message)
        where TMessage : IOutboxMessage
    {
        await using var scope = instance.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
        var ticket = scope.ServiceProvider.GetRequiredService<IOutbox<InstanceDbContext>>().AddOnSave(context, message);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return ticket;
    }

    /// <summary>
    /// Runs one iteration of the dispatch task of an instance in a scope of its own, as the recurring task host does.
    /// </summary>
    /// <param name="instance">The instance whose dispatch task runs.</param>
    /// <returns>A task that completes with the iteration.</returns>
    protected static async Task RunDispatchIterationAsync(IHost instance)
    {
        await using var scope = instance.Services.CreateAsyncScope();
        var task = new OutboxDispatchRecurringTask<InstanceDbContext>(scope.ServiceProvider.GetRequiredService<IOutboxProcessor<InstanceDbContext>>());
        await task.RunAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Reads every row of the outbox table, untracked.
    /// </summary>
    /// <param name="instance">The instance to read through.</param>
    /// <returns>Every row of the table.</returns>
    protected static async Task<List<OutboxMessage>> GetMessagesAsync(IHost instance)
    {
        await using var scope = instance.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InstanceDbContext>()
            .Set<OutboxMessage>()
            .AsNoTracking()
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Inserts an outbox row straight into the table, bypassing serialization, e.g. one with a payload its type cannot read.
    /// </summary>
    /// <param name="instance">The instance to write through.</param>
    /// <param name="messageType">The key stored in the row.</param>
    /// <param name="payload">The payload stored in the row.</param>
    /// <param name="availableAtUtc">When the row becomes available, also stored as when it occurred.</param>
    /// <returns>The identity of the row.</returns>
    protected static async Task<Guid> AddRawRowAsync(IHost instance, string messageType, string payload, DateTime availableAtUtc)
    {
        await using var scope = instance.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<InstanceDbContext>();
        var id = Guid.CreateVersion7();

        // SQLite stores a GUID as uppercase text
        var storedId = id.ToString().ToUpperInvariant();
        var stamp = Guid.CreateVersion7().ToString().ToUpperInvariant();
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "OutboxMessage" ("Id", "MessageType", "Payload", "OccurredAt", "AvailableAt", "Attempts", "ConcurrencyStamp") VALUES ({storedId}, {messageType}, {payload}, {availableAtUtc}, {availableAtUtc}, {0}, {stamp})""",
            TestContext.Current.CancellationToken);

        return id;
    }

    /// <summary>
    /// Runs an action and returns what it threw.
    /// </summary>
    /// <param name="action">The action to run.</param>
    /// <returns>The exception thrown, or null when the action completed.</returns>
    protected static async Task<Exception?> RecordAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>
    /// Runs an action and returns what it threw.
    /// </summary>
    /// <typeparam name="TResult">The result of the action, ignored.</typeparam>
    /// <param name="action">The action to run.</param>
    /// <returns>The exception thrown, or null when the action completed.</returns>
    protected static async Task<Exception?> RecordAsync<TResult>(Func<Task<TResult>> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>
    /// Disposes every instance and deletes the shared database.
    /// </summary>
    /// <param name="disposing"><see langword="true"/> when called from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
        {
            return;
        }

        foreach (var instance in _instances)
        {
            instance.Dispose();
        }

        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_databasePath);
        }
        catch (IOException)
        {
            // Left to the OS temp cleanup
        }
    }

    /// <summary>
    /// Builds an instance over the shared database and creates the database if it does not exist yet.
    /// </summary>
    /// <param name="configure">The message types of its outbox.</param>
    /// <param name="configureOptions">Its outbox options, with <see cref="OutboxOptions{TDbContext}.ClockSkewTolerance"/> set to zero beforehand.</param>
    /// <param name="configureContext">Its context options, e.g. no tracking by default.</param>
    /// <param name="detectChangesAutomatically">Whether its context detects changes automatically.</param>
    /// <param name="time">Its own clock, instead of <see cref="Time"/>.</param>
    /// <param name="interceptor">An interceptor added to its context.</param>
    /// <returns>The instance, not started.</returns>
    protected async Task<IHost> CreateInstanceAsync(
        Action<OutboxConfig> configure,
        Action<OutboxOptions<InstanceDbContext>>? configureOptions = null,
        Action<DbContextOptionsBuilder>? configureContext = null,
        bool detectChangesAutomatically = true,
        TimeProvider? time = null,
        IInterceptor? interceptor = null)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton(time ?? Time);
        builder.Services.AddSingleton(Hooks);
        builder.Services.AddSingleton<ILoggerProvider>(Logger);
        builder.Services.AddSingleton(new InstanceContextSettings(detectChangesAutomatically));
        builder.Services.AddDbContext<InstanceDbContext>(options =>
        {
            options.UseSqlite($"Data Source={_databasePath}");
            if (interceptor is not null)
            {
                options.AddInterceptors(interceptor);
            }

            configureContext?.Invoke(options);
        });
        builder.AddOutbox<InstanceDbContext>(
            options =>
            {
                // The instances share one clock unless a test gives one its own, so a lease ends exactly when it says
                options.ClockSkewTolerance = TimeSpan.Zero;
                configureOptions?.Invoke(options);
            },
            configure);

        var instance = builder.Build();
        _instances.Add(instance);

        await using var scope = instance.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InstanceDbContext>().Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);

        return instance;
    }

    /// <summary>
    /// The context of every instance.
    /// </summary>
    protected sealed class InstanceDbContext : DbContext
    {
        public InstanceDbContext(DbContextOptions<InstanceDbContext> options, InstanceContextSettings settings)
            : base(options)
        {
            ChangeTracker.AutoDetectChangesEnabled = settings.DetectChangesAutomatically;
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.AddOutbox("OutboxMessage");
        }
    }

    /// <summary>
    /// How the context of an instance tracks its entities, set in its constructor as an application would.
    /// </summary>
    /// <param name="DetectChangesAutomatically">The value of <see cref="Microsoft.EntityFrameworkCore.ChangeTracking.ChangeTracker.AutoDetectChangesEnabled"/>.</param>
    protected sealed record InstanceContextSettings(bool DetectChangesAutomatically);

    /// <summary>
    /// What the handlers of every instance record and do.
    /// </summary>
    protected sealed class InstanceHandlerHooks
    {
        public ConcurrentQueue<string> Handled { get; } = [];

        public Func<string, CancellationToken, Task> OnHandleAsync { get; set; } = static (_, _) => Task.CompletedTask;
    }

    protected sealed record InstanceMessage(string Text) : IOutboxMessage
    {
        public static OutboxMessageType MessageType => "instance.message.v1";
    }

    protected sealed class InstanceMessageHandler(InstanceHandlerHooks hooks) : IOutboxMessageHandler<InstanceMessage>
    {
        public async Task HandleAsync(InstanceMessage message, CancellationToken cancellationToken)
        {
            hooks.Handled.Enqueue(message.Text);
            await hooks.OnHandleAsync(message.Text, cancellationToken);
        }
    }
}
