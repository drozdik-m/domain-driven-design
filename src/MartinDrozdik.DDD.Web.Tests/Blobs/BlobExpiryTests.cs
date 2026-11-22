using System.Text;
using MartinDrozdik.DDD.Blobs;
using MartinDrozdik.DDD.Blobs.Errors;
using MartinDrozdik.DDD.Testing;
using MartinDrozdik.DDD.Testing.Blobs;
using MartinDrozdik.DDD.Web.Tests.App;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MartinDrozdik.DDD.Web.Tests.Blobs;

/// <summary>
/// Verifies that a blob past its expiry is no longer served, whether the sweep has removed it yet or not.
/// </summary>
public class BlobExpiryTests(ITestOutputHelper testOutputHelper)
{
    private static readonly DateTimeOffset s_initialTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Reading_the_row_of_a_blob_past_its_expiry_fails_before_the_sweep_removes_it()
    {
        // Arrange
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper).WithFakeTime(time).Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var added = await storage.UploadAsync(context, CreateRequest() with { ExpiresAt = s_initialTime.AddHours(1) });
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.ChangeTracker.Clear();
        time.Advance(TimeSpan.FromHours(2));

        // Act
        var result = await storage.GetAsync(context, added.Value.Id, TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure();
        Assert.Equal(BlobErrorCodes.BlobNotFound, result.Error.Code);
    }

    [Fact]
    public async Task Opening_the_content_of_a_blob_past_its_expiry_fails_before_the_sweep_removes_it()
    {
        // Arrange
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper).WithFakeTime(time).Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var added = await storage.UploadAsync(context, CreateRequest() with { ExpiresAt = s_initialTime.AddHours(1) });
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.ChangeTracker.Clear();
        time.Advance(TimeSpan.FromHours(2));

        // Act
        var result = await storage.OpenReadAsync(context, added.Value.Id, TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure();
        Assert.Equal(BlobErrorCodes.BlobNotFound, result.Error.Code);
    }

    [Fact]
    public async Task A_blob_is_no_longer_served_from_the_instant_it_expires()
    {
        // Arrange
        // The same instant the sweep counts as expired
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper).WithFakeTime(time).Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var added = await storage.UploadAsync(context, CreateRequest() with { ExpiresAt = s_initialTime.AddHours(1) });
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.ChangeTracker.Clear();
        time.Advance(TimeSpan.FromHours(1));

        // Act
        var result = await storage.GetAsync(context, added.Value.Id, TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure();
        Assert.Equal(BlobErrorCodes.BlobNotFound, result.Error.Code);
    }

    [Fact]
    public async Task A_blob_is_served_with_its_content_until_it_expires()
    {
        // Arrange
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper).WithFakeTime(time).Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var added = await storage.UploadAsync(context, CreateRequest() with { ExpiresAt = s_initialTime.AddHours(1) });
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.ChangeTracker.Clear();
        time.Advance(TimeSpan.FromMinutes(59));

        // Act
        var row = await storage.GetAsync(context, added.Value.Id, TestContext.Current.CancellationToken);
        var content = await storage.OpenReadAsync(context, added.Value.Id, TestContext.Current.CancellationToken);

        // Assert
        row.IsSuccess();
        content.IsSuccess();
        await using var stream = content.Value.Content;
        using var reader = new StreamReader(stream);
        Assert.Equal("hello", await reader.ReadToEndAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_blob_whose_expiry_was_cleared_is_served_long_after_the_old_expiry()
    {
        // Arrange
        var time = new FakeTimeProvider(s_initialTime);
        using var app = new TestedWebAppBuilder(testOutputHelper).WithFakeTime(time).Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage<TestDbContext>>();
        var added = await storage.UploadAsync(context, CreateRequest() with { ExpiresAt = s_initialTime.AddHours(1) });
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        added.Value.SetExpiry(null);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.ChangeTracker.Clear();
        time.Advance(TimeSpan.FromDays(30));

        // Act
        var result = await storage.GetAsync(context, added.Value.Id, TestContext.Current.CancellationToken);

        // Assert
        result.IsSuccess();
        Assert.Null(result.Value.ExpiresAt);
    }

    private static BlobUploadRequest CreateRequest()
        => new()
        {
            Container = TestBlobContainers.Invoices,
            Content = new MemoryStream(Encoding.UTF8.GetBytes("hello")),
            OriginalFileName = "report.pdf",
            ContentType = "application/pdf",
        };
}
