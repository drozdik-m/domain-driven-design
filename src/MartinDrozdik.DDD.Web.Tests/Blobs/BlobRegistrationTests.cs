using MartinDrozdik.DDD.Blobs;
using MartinDrozdik.DDD.Blobs.Exceptions;
using MartinDrozdik.DDD.Blobs.Outbox;
using MartinDrozdik.DDD.Blobs.Stores;
using MartinDrozdik.DDD.Blobs.Sweepers;
using MartinDrozdik.DDD.Outbox;
using MartinDrozdik.DDD.Testing.Blobs;
using MartinDrozdik.DDD.Web.Blobs;
using MartinDrozdik.DDD.Web.Blobs.Outbox;
using MartinDrozdik.DDD.Web.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace MartinDrozdik.DDD.Web.Tests.Blobs;

/// <summary>
/// Verifies how blob storage registers into a container, without a running application.
/// </summary>
public class BlobRegistrationTests
{
    private static readonly BlobContainer s_invoices = "invoices";
    private static readonly BlobContainer s_avatars = "avatars";

    [Fact]
    public void Blobs_over_the_context_of_the_outbox_resolve()
    {
        // Arrange
        var builder = CreateBuilder();
        builder.AddOutbox<CatalogueDbContext>(config => config.WithBlobs());

        // Act
        builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithContainer(s_invoices));
        using var host = builder.Build();

        // Assert
        using var scope = host.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IBlobStorage<CatalogueDbContext>>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IBlobSweeper>());
    }

    [Fact]
    public void Adding_blobs_without_the_outbox_of_their_context_throws_naming_it()
    {
        // Arrange
        var builder = CreateBuilder();
        builder.AddOutbox<OtherDbContext>(config => config.WithBlobs());

        // Act
        // The removals would be tracked in a context that the sweep never saves
        var exception = Assert.Throws<BlobException>(() =>
            builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithContainer(s_invoices)));

        // Assert
        Assert.Contains(nameof(CatalogueDbContext), exception.Message, StringComparison.Ordinal);
        Assert.Contains("AddOutbox", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Adding_blobs_over_an_outbox_that_does_not_deliver_the_blob_messages_throws()
    {
        // Arrange
        var builder = CreateBuilder();
        builder.AddOutbox<CatalogueDbContext>(_ => { });

        // Act
        // Nothing would ever delete the content of a removed blob
        var exception = Assert.Throws<BlobException>(() =>
            builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithContainer(s_invoices)));

        // Assert
        Assert.Contains("WithBlobs()", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Adding_blobs_over_an_outbox_that_maps_the_blob_key_to_another_type_throws()
    {
        // Arrange
        // The key of DeleteBlobMessage is taken, but by a type that is not DeleteBlobMessage
        var builder = CreateBuilder();
        builder.AddOutbox<CatalogueDbContext>(config => config.WithMessage<ImpostorDeleteBlobMessage, ImpostorDeleteBlobMessageHandler>());

        // Act
        var exception = Assert.Throws<BlobException>(() =>
            builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithContainer(s_invoices)));

        // Assert
        Assert.Contains("WithBlobs()", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Adding_blobs_a_second_time_throws()
    {
        // Arrange
        var builder = CreateBuilder();
        builder.AddOutbox<CatalogueDbContext>(config => config.WithBlobs());
        builder.AddOutbox<OtherDbContext>(config => config.WithBlobs());
        builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithContainer(s_invoices));

        // Act
        // The second registry would be dropped, and its containers with it
        var overAnotherContext = Assert.Throws<BlobException>(() =>
            builder.AddBlobs<OtherDbContext>(blobs => blobs.WithContainer(s_avatars)));
        var overTheSameContext = Assert.Throws<BlobException>(() =>
            builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithContainer(s_avatars)));

        // Assert
        Assert.Contains("already added", overAnotherContext.Message, StringComparison.Ordinal);
        Assert.Contains("already added", overTheSameContext.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_blob_messages_may_ride_on_several_outboxes_with_one_handler()
    {
        // Arrange
        var builder = CreateBuilder();

        // Act
        builder.AddOutbox<CatalogueDbContext>(config => config.WithBlobs());
        builder.AddOutbox<OtherDbContext>(config => config.WithBlobs());
        builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithContainer(s_invoices));

        // Assert
        Assert.Single(builder.Services, d => d.ServiceType == typeof(IOutboxMessageHandler<DeleteBlobMessage>));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_sweep_without_any_pass_fails_the_application_at_startup(int maxSweepPasses)
    {
        // Arrange
        var builder = CreateBuilder();
        builder.AddOutbox<CatalogueDbContext>(config => config.WithBlobs());
        builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithSweep(options => options.MaxPasses = maxSweepPasses));
        using var host = builder.Build();

        // Act
        // Assert
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));
        Assert.Contains(exception.Failures, failure => failure.Contains("sweep passes", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Invalid_options_of_one_container_fail_the_application_at_startup_naming_it()
    {
        // Arrange
        var builder = CreateBuilder();
        builder.AddOutbox<CatalogueDbContext>(config => config.WithBlobs());
        builder.AddBlobs<CatalogueDbContext>(blobs => blobs
            .WithContainer(s_invoices)
            .WithContainer(s_avatars, options => options.MaxSize = 0));
        using var host = builder.Build();

        // Act
        // Assert
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));
        var failure = Assert.Single(exception.Failures);
        Assert.Contains("'avatars'", failure, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("image/PNG")]
    [InlineData("text/plain; charset=utf-8")]
    [InlineData(" image/png")]
    [InlineData("png")]
    [InlineData("")]
    public async Task An_allowed_content_type_that_could_never_match_fails_the_application_at_startup(string contentType)
    {
        // Arrange
        var builder = CreateBuilder();
        builder.AddOutbox<CatalogueDbContext>(config => config.WithBlobs());
        builder.AddBlobs<CatalogueDbContext>(blobs => blobs
            .WithContainer(s_invoices, options => options.AllowedContentTypes = new HashSet<string>(StringComparer.Ordinal) { "application/pdf", contentType }));
        using var host = builder.Build();

        // Act
        // Assert
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));
        var failure = Assert.Single(exception.Failures);
        Assert.Contains($"allowed content type '{contentType}'", failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Allowed_content_types_written_the_way_a_blob_records_them_start_the_application()
    {
        // Arrange
        var builder = CreateBuilder();
        builder.AddOutbox<CatalogueDbContext>(config => config.WithBlobs());
        builder.AddBlobs<CatalogueDbContext>(blobs => blobs
            .WithContainer(s_invoices, options => options.AllowedContentTypes = new HashSet<string>(StringComparer.Ordinal) { "application/pdf", "image/svg+xml", "application/vnd.ms-excel" }));
        using var host = builder.Build();

        // Act
        var exception = await Record.ExceptionAsync(() => host.StartAsync(TestContext.Current.CancellationToken));
        await host.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public void Registering_a_container_twice_fails()
    {
        // Arrange
        var builder = CreateBuilder();
        builder.AddOutbox<CatalogueDbContext>(config => config.WithBlobs());

        // Act
        var register = () => builder.AddBlobs<CatalogueDbContext>(blobs => blobs
            .WithContainer(s_invoices)
            .WithContainer(s_invoices));

        // Assert
        var exception = Assert.Throws<BlobException>(register);
        Assert.Contains("registered twice", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Giving_a_container_two_folders_fails()
    {
        // Arrange
        var builder = CreateBuilder();
        var root = CreateRoot();

        // Act
        var register = () => builder.AddFileBlobStore(files => files
            .WithContainer(s_invoices, Path.Combine(root, "a"))
            .WithContainer(s_invoices, Path.Combine(root, "b")));

        // Assert
        Assert.Throws<BlobException>(register);
    }

    [Fact]
    public async Task A_registered_container_without_a_folder_fails_the_application_at_startup()
    {
        // Arrange
        var root = CreateRoot();
        var builder = CreateFileStoreBuilder();
        builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithContainer(s_invoices).WithContainer(s_avatars));
        builder.AddFileBlobStore(files => files.WithContainer(s_invoices, Path.Combine(root, "invoices")));
        using var host = builder.Build();

        // Act
        // Assert
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));
        var failure = Assert.Single(exception.Failures);
        Assert.Contains("'avatars' is registered but has no folder", failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_folder_of_a_container_nobody_registered_fails_the_application_at_startup()
    {
        // Arrange
        var root = CreateRoot();
        var builder = CreateFileStoreBuilder();
        builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithContainer(s_invoices));
        builder.AddFileBlobStore(files => files
            .WithContainer(s_invoices, Path.Combine(root, "invoices"))
            .WithContainer(s_avatars, Path.Combine(root, "avatars")));
        using var host = builder.Build();

        // Act
        // Assert
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));
        var failure = Assert.Single(exception.Failures);
        Assert.Contains("'avatars' has a folder in the file store but is not registered", failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_container_configured_without_a_folder_fails_the_application_at_startup()
    {
        // Arrange
        var builder = CreateFileStoreBuilder();
        builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithContainer(s_invoices));
        builder.AddFileBlobStore(files => files.WithContainer(s_invoices, _ => { }));
        using var host = builder.Build();

        // Act
        // Assert
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));
        var failure = Assert.Single(exception.Failures);
        Assert.Contains("'invoices' has an empty folder", failure, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("shared", "shared")]
    [InlineData("shared", "shared/")]
    [InlineData("shared", "SHARED")]
    [InlineData("outer", "outer/inner")]
    public async Task Containers_whose_folders_overlap_fail_the_application_at_startup(string invoicesFolder, string avatarsFolder)
    {
        // Arrange
        // Isolation: no container may see the files of another
        var root = CreateRoot();
        var builder = CreateFileStoreBuilder();
        builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithContainer(s_invoices).WithContainer(s_avatars));
        builder.AddFileBlobStore(files => files
            .WithContainer(s_invoices, Path.Combine(root, invoicesFolder))
            .WithContainer(s_avatars, Path.Combine(root, avatarsFolder)));
        using var host = builder.Build();

        // Act
        // Assert
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));
        var failure = Assert.Single(exception.Failures);
        Assert.Contains("overlap", failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Containers_in_sibling_folders_with_a_common_prefix_start()
    {
        // Arrange
        // "scans" and "scans-old" share a prefix, not a folder
        var root = CreateRoot();
        var builder = CreateFileStoreBuilder();
        builder.AddBlobs<CatalogueDbContext>(blobs => blobs.WithContainer(s_invoices).WithContainer(s_avatars));
        builder.AddFileBlobStore(files => files
            .WithContainer(s_invoices, Path.Combine(root, "scans"))
            .WithContainer(s_avatars, Path.Combine(root, "scans-old")));
        using var host = builder.Build();

        // Act
        var exception = await Record.ExceptionAsync(() => host.StartAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Null(exception);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_worker_whose_outbox_delivers_blob_messages_without_a_store_fails_at_startup()
    {
        // Arrange
        // The documented worker: the identical outbox plus the dispatch task, but no AddFileBlobStore
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddDbContext<CatalogueDbContext>(options => options.UseSqlite("Data Source=:memory:"));
        builder.AddOutbox<CatalogueDbContext>(config => config.WithBlobs());
        builder.AddOutboxDispatchRecurringTask<CatalogueDbContext>(schedule => schedule.Period = TimeSpan.FromHours(1));
        using var host = builder.Build();

        // Act
        // Assert
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));
        var failure = Assert.Single(exception.Failures);
        Assert.Contains(nameof(IBlobStore), failure, StringComparison.Ordinal);
        Assert.Contains(nameof(Web.Blobs.HostApplicationBuilderExtensions.AddFileBlobStore), failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_store_added_after_the_outbox_that_delivers_blob_messages_starts_the_application()
    {
        // Arrange
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddDbContext<CatalogueDbContext>(options => options.UseSqlite("Data Source=:memory:"));
        builder.AddOutbox<CatalogueDbContext>(config => config.WithBlobs());
        builder.Services.AddSingleton<IBlobStore, InMemoryBlobStore>();
        using var host = builder.Build();

        // Act
        var exception = await Record.ExceptionAsync(() => host.StartAsync(TestContext.Current.CancellationToken));
        await host.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public async Task Blob_messages_delivered_by_two_outboxes_check_the_store_once()
    {
        // Arrange
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddDbContext<CatalogueDbContext>(options => options.UseSqlite("Data Source=:memory:"));
        builder.Services.AddDbContext<OtherDbContext>(options => options.UseSqlite("Data Source=:memory:"));
        builder.AddOutbox<CatalogueDbContext>(config => config.WithBlobs());
        builder.AddOutbox<OtherDbContext>(config => config.WithBlobs());
        using var host = builder.Build();

        // Act
        // Assert
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));
        Assert.Single(exception.Failures);
    }

    /// <summary>
    /// Builds a folder path of this test's own. Nothing is created in it - startup validation only compares paths.
    /// </summary>
    /// <returns>The path.</returns>
    private static string CreateRoot() => Path.Combine(Path.GetTempPath(), $"{Guid.CreateVersion7():N}_blobs");

    /// <summary>
    /// Builds an application with the outbox, ready for blob storage over the real file store.
    /// </summary>
    /// <returns>The builder.</returns>
    private static HostApplicationBuilder CreateFileStoreBuilder()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddDbContext<CatalogueDbContext>(options => options.UseSqlite("Data Source=:memory:"));
        builder.AddOutbox<CatalogueDbContext>(config => config.WithBlobs());
        return builder;
    }

    private static HostApplicationBuilder CreateBuilder()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddDbContext<CatalogueDbContext>(options => options.UseSqlite("Data Source=:memory:"));
        builder.Services.AddDbContext<OtherDbContext>(options => options.UseSqlite("Data Source=:memory:"));
        builder.Services.AddSingleton<IBlobStore, InMemoryBlobStore>();
        return builder;
    }

    private sealed class CatalogueDbContext(DbContextOptions<CatalogueDbContext> options) : DbContext(options);

    private sealed class OtherDbContext(DbContextOptions<OtherDbContext> options) : DbContext(options);

    private sealed record ImpostorDeleteBlobMessage(string Path) : IOutboxMessage
    {
        public static OutboxMessageType MessageType => DeleteBlobMessage.MessageType;
    }

    private sealed class ImpostorDeleteBlobMessageHandler : IOutboxMessageHandler<ImpostorDeleteBlobMessage>
    {
        public Task HandleAsync(ImpostorDeleteBlobMessage message, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
