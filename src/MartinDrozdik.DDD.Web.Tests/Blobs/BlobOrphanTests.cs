using System.Text;
using System.Transactions;
using MartinDrozdik.DDD.Blobs;
using MartinDrozdik.DDD.Blobs.Exceptions;
using MartinDrozdik.DDD.Blobs.Models;
using MartinDrozdik.DDD.Blobs.Stores;
using MartinDrozdik.DDD.Testing.Blobs;
using MartinDrozdik.DDD.Testing.Outbox;
using MartinDrozdik.DDD.Web.Blobs;
using MartinDrozdik.DDD.Web.Blobs.Options;
using MartinDrozdik.DDD.Web.Outbox.Models;
using MartinDrozdik.DDD.Web.Tests.App;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MartinDrozdik.DDD.Web.Tests.Blobs;

/// <summary>
/// Verifies the half of the module's atomicity story that runs the other way from deletion: content written by
/// a transaction that never committed is removed, and content whose row did commit never is.
/// </summary>
/// <remarks>
/// Every upload saves the removal of its own content through the outbox before writing it, and cancels that
/// removal in the commit that catalogues the blob.
/// </remarks>
public class BlobOrphanTests(ITestOutputHelper testOutputHelper)
{
    private static readonly DateTimeOffset s_initialTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Content_no_row_claims_is_removed_once_the_grace_period_has_passed()
    {
        // Arrange
        // Exactly what a rolled-back upload leaves behind: content was written, the row never committed
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper).WithFakeTime(time).WithInMemoryBlobStore().Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = scope.ServiceProvider.GetRequiredService<IBlobStore>();

        var added = await storage.UploadAsync(context, CreateRequest());

        // Act
        time.Advance(GracePeriod(scope) + TimeSpan.FromMinutes(1));
        await app.ProcessOutboxAsync<TestDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(await store.ExistsAsync(added.Value.Key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Content_inside_the_grace_period_survives_even_though_no_row_claims_it_yet()
    {
        // Arrange
        // Between writing the content and committing the row, every legitimate upload looks like an orphan
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper).WithFakeTime(time).WithInMemoryBlobStore().Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = scope.ServiceProvider.GetRequiredService<IBlobStore>();

        var added = await storage.UploadAsync(context, CreateRequest());

        // Act
        time.Advance(TimeSpan.FromMinutes(1));
        await app.ProcessOutboxAsync<TestDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(await store.ExistsAsync(added.Value.Key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_committed_upload_cancels_the_removal_of_its_content()
    {
        // Arrange
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper).WithFakeTime(time).WithInMemoryBlobStore().Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = scope.ServiceProvider.GetRequiredService<IBlobStore>();

        var added = await storage.UploadAsync(context, CreateRequest());

        // Act
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromDays(30));
        await app.ProcessOutboxAsync<TestDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, await CountMessagesAsync(context));
        Assert.True(await store.ExistsAsync(added.Value.Key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_upload_that_outlasts_the_grace_period_keeps_its_content_when_saved_before_the_cleanup_runs()
    {
        // Arrange
        // A large upload over a slow link: by the time its last byte arrives, the cleanup is already due
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper).WithFakeTime(time).WithInMemoryBlobStore().Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = scope.ServiceProvider.GetRequiredService<IBlobStore>();
        var uploadTime = GracePeriod(scope) + TimeSpan.FromMinutes(10);

        var added = await storage.UploadAsync(context, CreateRequest() with { Content = new SlowStream(Encoding.UTF8.GetBytes("hello"), time, uploadTime) });

        // Act
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        await app.ProcessOutboxAsync<TestDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(await store.ExistsAsync(added.Value.Key, TestContext.Current.CancellationToken));
        Assert.Equal(1, await context.Set<Blob>().AsNoTracking().CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_upload_whose_transaction_outlasts_the_grace_period_is_refused_at_commit()
    {
        // Arrange
        // With a two-hour grace period, the caller keeps its transaction open for three hours, and meanwhile the
        // outbox removes the content as an orphan. Committing the row now would catalogue content that is gone.
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper)
            .WithFakeTime(time)
            .WithInMemoryBlobStore()
            .WithServices(services => services.Configure<BlobContainerOptions>(TestBlobContainers.Invoices, o => o.OrphanGracePeriod = TimeSpan.FromHours(2)))
            .Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = scope.ServiceProvider.GetRequiredService<IBlobStore>();

        var added = await storage.UploadAsync(context, CreateRequest());
        time.Advance(TimeSpan.FromHours(3));
        await app.ProcessOutboxAsync<TestDbContext>(TestContext.Current.CancellationToken);

        // Act
        var commit = () => context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Assert
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(commit);
        Assert.False(await store.ExistsAsync(added.Value.Key, TestContext.Current.CancellationToken));
        using var other = app.Services.CreateScope();
        var otherContext = other.ServiceProvider.GetRequiredService<TestDbContext>();
        Assert.Equal(0, await otherContext.Set<Blob>().AsNoTracking().CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_upload_whose_content_was_removed_while_it_arrived_fails_and_is_cleaned_up()
    {
        // Arrange
        // The upload takes longer than the grace period, and the removal runs before the last byte arrives
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper).WithFakeTime(time).WithInMemoryBlobStore().Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = (InMemoryBlobStore)scope.ServiceProvider.GetRequiredService<IBlobStore>();
        var gracePeriod = GracePeriod(scope);
        var request = CreateRequest() with
        {
            Content = new InterruptedStream(Encoding.UTF8.GetBytes("hello"), async () =>
            {
                time.Advance(gracePeriod + TimeSpan.FromMinutes(1));
                await app.ProcessOutboxAsync<TestDbContext>(TestContext.Current.CancellationToken);
            }),
        };

        // Act
        var upload = () => storage.UploadAsync(context, request);

        // Assert
        // The content that did arrive is removed at once, since nothing will ever point at it
        await Assert.ThrowsAsync<BlobUploadReclaimedException>(upload);
        Assert.Equal(0, store.Count);
        Assert.Equal(0, await CountMessagesAsync(context));
    }

    [Fact]
    public async Task A_reclaimed_upload_whose_content_cannot_be_deleted_is_logged_as_an_error_naming_its_key()
    {
        // Arrange
        // The cleanup runs before the last byte arrives, and the store is down when the upload notices
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper)
            .WithFakeTime(time)
            .WithInMemoryBlobStore()
            .WithTestingLogger(out var logger)
            .Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = (InMemoryBlobStore)scope.ServiceProvider.GetRequiredService<IBlobStore>();
        var gracePeriod = GracePeriod(scope);
        BlobKey? key = null;
        var request = CreateRequest() with
        {
            Content = new InterruptedStream(Encoding.UTF8.GetBytes("hello"), async () =>
            {
                time.Advance(gracePeriod + TimeSpan.FromMinutes(1));
                await app.ProcessOutboxAsync<TestDbContext>(TestContext.Current.CancellationToken);
                store.FailOn(key!, new BlobException("The store is down."));
            }),
        };
        var upload = storage.PrepareUpload(context, request);
        key = upload.Value.Key;
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var addOnSave = () => storage.AddOnSaveAsync(context, upload.Value, TestContext.Current.CancellationToken);

        // Assert
        // Nothing is saved behind the caller's back: the log is the only thing left pointing at the content
        await Assert.ThrowsAsync<BlobUploadReclaimedException>(addOnSave);
        var error = Assert.Single(logger.From(typeof(BlobStorage<>).Namespace!).FindAll(entry => entry.Level == LogLevel.Error));
        Assert.Contains(key.Path, error.Message, StringComparison.Ordinal);
        Assert.IsType<BlobException>(error.Exception);
        Assert.Equal(0, await CountMessagesAsync(context));
    }

    [Fact]
    public async Task A_reclaimed_upload_whose_caller_gave_up_after_the_write_still_has_its_content_removed()
    {
        // Arrange
        // The client disconnects right after the last byte was written, which cancels the caller's token
        var time = new FakeTimeProvider(s_initialTime);
        using var giveUp = new CancellationTokenSource();
        using var app = new TestedWebAppBuilder(testOutputHelper)
            .WithFakeTime(time)
            .WithInMemoryBlobStore()
            .WithServices(services =>
            {
                services.AddSingleton(provider => new InMemoryBlobStore(provider.GetRequiredService<TimeProvider>()));
                services.AddSingleton<IBlobStore>(provider => new CancelAfterWriteBlobStore(provider.GetRequiredService<InMemoryBlobStore>(), giveUp));
            })
            .Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = scope.ServiceProvider.GetRequiredService<InMemoryBlobStore>();
        var gracePeriod = GracePeriod(scope);
        var request = CreateRequest() with
        {
            Content = new InterruptedStream(Encoding.UTF8.GetBytes("hello"), async () =>
            {
                time.Advance(gracePeriod + TimeSpan.FromMinutes(1));
                await app.ProcessOutboxAsync<TestDbContext>(TestContext.Current.CancellationToken);
            }),
        };
        var upload = storage.PrepareUpload(context, request);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var addOnSave = () => storage.AddOnSaveAsync(context, upload.Value, giveUp.Token);

        // Assert
        await Assert.ThrowsAsync<BlobUploadReclaimedException>(addOnSave);
        Assert.True(giveUp.IsCancellationRequested);
        Assert.Equal(0, store.Count);
        Assert.Equal(0, await CountMessagesAsync(context));
    }

    [Fact]
    public async Task An_upload_refused_for_a_value_its_row_cannot_hold_leaves_nothing_behind()
    {
        // Arrange
        // Who stores the blob does not fit its column, and the caller then saves its other work anyway.
        // The refusal has to come before any content is written, or the content waits for its removal.
        using var app = new TestedWebAppBuilder(testOutputHelper).WithInMemoryBlobStore().Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = (InMemoryBlobStore)scope.ServiceProvider.GetRequiredService<IBlobStore>();
        var request = CreateRequest() with { CreatedBy = new string('a', Blob.CreatedByMaxLength + 1) };

        // Act
        var result = await storage.UploadAsync(context, request);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal(0, store.Count);
        Assert.Equal(0, await CountMessagesAsync(context));
    }

    [Fact]
    public async Task A_deleted_blob_whose_content_cannot_be_removed_right_now_is_retried_by_the_outbox()
    {
        // Arrange
        // The row is gone once the delete has saved, so the message is the only thing still leading to the content
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper).WithFakeTime(time).WithInMemoryBlobStore().Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = (InMemoryBlobStore)scope.ServiceProvider.GetRequiredService<IBlobStore>();

        var added = await storage.UploadAsync(context, CreateRequest());
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        await storage.DeleteOnSaveAsync(context, added.Value, TestContext.Current.CancellationToken);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        store.FailOn(added.Value.Key, new IOException("The file is locked."));
        await app.ProcessOutboxAsync<TestDbContext>(TestContext.Current.CancellationToken);

        // Act
        store.Heal(added.Value.Key);
        time.Advance(TimeSpan.FromDays(1));
        await app.ProcessOutboxAsync<TestDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, await context.Set<Blob>().AsNoTracking().CountAsync(TestContext.Current.CancellationToken));
        Assert.False(await store.ExistsAsync(added.Value.Key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Content_of_an_upload_whose_cleanup_was_rolled_back_with_its_transaction_does_not_stay_forever()
    {
        // Arrange
        // A unit of work that wraps the whole command in one transaction: save 1 is flushed, but not committed
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper).WithFakeTime(time).WithInMemoryBlobStore().Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = (InMemoryBlobStore)scope.ServiceProvider.GetRequiredService<IBlobStore>();

        // Act
        await using (var transaction = await context.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            try
            {
                await storage.UploadAsync(context, CreateRequest());
            }
            catch (InvalidOperationException)
            {
                // Refusing to write the content inside an uncommitted transaction is an acceptable fix too
            }

            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        }

        context.ChangeTracker.Clear();
        time.Advance(GracePeriod(scope) + TimeSpan.FromMinutes(1));
        await app.ProcessOutboxAsync<TestDbContext>(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task Writing_an_upload_inside_a_transaction_is_refused_before_any_content_is_written()
    {
        // Arrange
        using var app = new TestedWebAppBuilder(testOutputHelper).WithInMemoryBlobStore().Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = (InMemoryBlobStore)scope.ServiceProvider.GetRequiredService<IBlobStore>();
        await using var transaction = await context.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);

        // Act
        var exception = await Record.ExceptionAsync(async () => _ = await storage.UploadAsync(context, CreateRequest()));

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task Writing_an_upload_inside_a_transaction_scope_is_refused_before_any_content_is_written()
    {
        // Arrange
        using var app = new TestedWebAppBuilder(testOutputHelper).WithInMemoryBlobStore().Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = (InMemoryBlobStore)scope.ServiceProvider.GetRequiredService<IBlobStore>();
        var upload = storage.PrepareUpload(context, CreateRequest());
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        Exception? exception;
        using (new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
        {
            exception = await Record.ExceptionAsync(async () => _ = await storage.AddOnSaveAsync(context, upload.Value, TestContext.Current.CancellationToken));
        }

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task Writing_an_upload_after_its_transaction_committed_stores_the_content()
    {
        // Arrange
        using var app = new TestedWebAppBuilder(testOutputHelper).WithInMemoryBlobStore().Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var store = (InMemoryBlobStore)scope.ServiceProvider.GetRequiredService<IBlobStore>();
        var upload = storage.PrepareUpload(context, CreateRequest());
        await using (var transaction = await context.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            await transaction.CommitAsync(TestContext.Current.CancellationToken);
        }

        // Act
        var added = await storage.AddOnSaveAsync(context, upload.Value, TestContext.Current.CancellationToken);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(added.IsSuccess);
        Assert.Equal(1, store.Count);
    }

    /// <summary>
    /// Reads how long an upload has to commit its row.
    /// </summary>
    /// <param name="scope">The scope of the test.</param>
    /// <returns>The grace period.</returns>
    private static TimeSpan GracePeriod(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IOptionsMonitor<BlobContainerOptions>>().Get(TestBlobContainers.Invoices).OrphanGracePeriod;

    /// <summary>
    /// Counts the outbox messages still waiting to be delivered.
    /// </summary>
    /// <param name="context">The context to count through.</param>
    /// <returns>The number of pending messages.</returns>
    private static Task<int> CountMessagesAsync(TestDbContext context)
        => context.Set<OutboxMessage>().AsNoTracking().CountAsync(m => m.ProcessedAt == null, TestContext.Current.CancellationToken);

    /// <summary>
    /// Builds a request storing a small file.
    /// </summary>
    /// <returns>The request.</returns>
    private static BlobUploadRequest CreateRequest()
        => new()
        {
            Container = TestBlobContainers.Invoices,
            Content = new MemoryStream(Encoding.UTF8.GetBytes("hello")),
            OriginalFileName = "report.pdf",
            ContentType = "application/pdf",
        };

    /// <summary>
    /// Content that takes a while to arrive, moving a fake clock forward as it is read.
    /// </summary>
    /// <param name="content">The content to serve.</param>
    /// <param name="time">The clock to move.</param>
    /// <param name="duration">How long the whole content takes to arrive.</param>
    private sealed class SlowStream(byte[] content, FakeTimeProvider time, TimeSpan duration) : MemoryStream(content)
    {
        private bool _delayed;

        /// <inheritdoc />
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_delayed)
            {
                _delayed = true;
                time.Advance(duration);
            }

            return base.ReadAsync(buffer, cancellationToken);
        }
    }

    /// <summary>
    /// A store that cancels the caller's token once the content is written, the way a client that disconnects does.
    /// </summary>
    /// <param name="inner">The store that keeps the content.</param>
    /// <param name="giveUp">The source of the caller's token.</param>
    private sealed class CancelAfterWriteBlobStore(InMemoryBlobStore inner, CancellationTokenSource giveUp) : IBlobStore
    {
        /// <inheritdoc />
        public async Task<BlobWriteReceipt> WriteAsync(BlobKey key, Stream content, BlobWriteOptions options, CancellationToken cancellationToken)
        {
            var receipt = await inner.WriteAsync(key, content, options, cancellationToken);
            await giveUp.CancelAsync();
            return receipt;
        }

        /// <inheritdoc />
        public Task<Stream?> OpenReadAsync(BlobKey key, CancellationToken cancellationToken) => inner.OpenReadAsync(key, cancellationToken);

        /// <inheritdoc />
        public Task<BlobStoreEntry?> GetEntryAsync(BlobKey key, CancellationToken cancellationToken) => inner.GetEntryAsync(key, cancellationToken);

        /// <inheritdoc />
        public Task<bool> ExistsAsync(BlobKey key, CancellationToken cancellationToken) => inner.ExistsAsync(key, cancellationToken);

        /// <inheritdoc />
        public Task<bool> DeleteAsync(BlobKey key, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return inner.DeleteAsync(key, cancellationToken);
        }

        /// <inheritdoc />
        public Task<bool> CopyAsync(BlobKey source, BlobKey destination, CancellationToken cancellationToken) => inner.CopyAsync(source, destination, cancellationToken);
    }

    /// <summary>
    /// Content during whose arrival something else happens, e.g. the outbox running on another instance.
    /// </summary>
    /// <param name="content">The content to serve.</param>
    /// <param name="meanwhile">What happens before the first byte is handed over.</param>
    private sealed class InterruptedStream(byte[] content, Func<Task> meanwhile) : MemoryStream(content)
    {
        private bool _interrupted;

        /// <inheritdoc />
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_interrupted)
            {
                _interrupted = true;
                await meanwhile();
            }

            return await base.ReadAsync(buffer, cancellationToken);
        }
    }
}
