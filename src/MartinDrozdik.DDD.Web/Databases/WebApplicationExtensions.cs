using MartinDrozdik.DDD.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MartinDrozdik.DDD.Web.Databases;

/// <summary>
/// Extensions for <see cref="WebApplication"/>.
/// </summary>
public static class WebApplicationExtensions
{
    /// <summary>
    /// Ensure that database of a context is deleted.
    /// </summary>
    /// <typeparam name="T">Type of the <see cref="DbContext"/>.</typeparam>
    /// <param name="app">The <see cref="WebApplication"/> where the <see cref="DbContext"/> is located.</param>
    /// <returns><see cref="Task"/>.</returns>
    public static async Task EnsureDeletedDatabaseAsync<T>(this WebApplication app)
        where T : DbContext
    {
        try
        {
            if (app.Logger.IsEnabled(LogLevel.Information))
            {
                app.Logger.LogInformation("Ensuring database for {DbContext} is deleted.", typeof(T).GetReadableName());
            }

            var deleted = await app.ExecuteContextOperationAsync<T, bool>(e => e.Database.EnsureDeletedAsync());
            if (app.Logger.IsEnabled(LogLevel.Information))
            {
                if (deleted)
                {
                    app.Logger.LogInformation("Database for {DbContext} was deleted.", typeof(T).GetReadableName());
                }
                else
                {
                    app.Logger.LogInformation("Database for {DbContext} did not exist.", typeof(T).GetReadableName());
                }
            }
        }
#pragma warning disable S2139 // Exceptions should be either logged or rethrown but not both
        catch (Exception e)
        {
            app.Logger.LogError(e, "An error occurred while deleting database for {DbContext}.", typeof(T).GetReadableName());
            throw;
        }
#pragma warning restore S2139 // Exceptions should be either logged or rethrown but not both
    }

    /// <summary>
    /// Ensure that database of a context is created.
    /// </summary>
    /// <typeparam name="T">Type of the <see cref="DbContext"/>.</typeparam>
    /// <param name="app">The <see cref="WebApplication"/> where the <see cref="DbContext"/> is located.</param>
    /// <returns><see cref="Task"/>.</returns>
    public static async Task EnsureCreatedDatabaseAsync<T>(this WebApplication app)
        where T : DbContext
    {
        try
        {
            if (app.Logger.IsEnabled(LogLevel.Information))
            {
                app.Logger.LogInformation("Ensuring database for {DbContext} is created.", typeof(T).GetReadableName());
            }

            var created = await app.ExecuteContextOperationAsync<T, bool>(e => e.Database.EnsureCreatedAsync());
            if (app.Logger.IsEnabled(LogLevel.Information))
            {
                if (created)
                {
                    app.Logger.LogInformation("Database for {DbContext} was created.", typeof(T).GetReadableName());
                }
                else
                {
                    app.Logger.LogInformation("Database for {DbContext} already existed.", typeof(T).GetReadableName());
                }
            }
        }
#pragma warning disable S2139 // Exceptions should be either logged or rethrown but not both
        catch (Exception e)
        {
            app.Logger.LogError(e, "An error occurred while creating database for {DbContext}.", typeof(T).GetReadableName());
            throw;
        }
#pragma warning restore S2139 // Exceptions should be either logged or rethrown but not both
    }

    /// <summary>
    /// Ensure that database of a context is migrated.
    /// </summary>
    /// <typeparam name="T">Type of the <see cref="DbContext"/>.</typeparam>
    /// <param name="app">The <see cref="WebApplication"/> where the <see cref="DbContext"/> is located.</param>
    /// <returns><see cref="Task"/>.</returns>
    public static async Task EnsureMigratedDatabaseAsync<T>(this WebApplication app)
        where T : DbContext
    {
        try
        {
            if (app.Logger.IsEnabled(LogLevel.Information))
            {
                app.Logger.LogInformation("Ensuring database for {DbContext} is migrated.", typeof(T).GetReadableName());
            }

            await app.ExecuteContextOperationAsync<T>(e => e.Database.MigrateAsync());
        }
#pragma warning disable S2139 // Exceptions should be either logged or rethrown but not both
        catch (Exception e)
        {
            app.Logger.LogError(e, "An error occurred while migrating database for {DbContext}.", typeof(T).GetReadableName());
            throw;
        }
#pragma warning restore S2139 // Exceptions should be either logged or rethrown but not both
    }

    /// <summary>
    /// Execute operation with a <see cref="DbContext"/> from the service provider.
    /// </summary>
    /// <typeparam name="T">Type of the <see cref="DbContext"/>.</typeparam>
    /// <param name="app">The <see cref="WebApplication"/> where the <see cref="DbContext"/> is located.</param>
    /// <param name="operation">The operation to execute.</param>
    /// <returns><see cref="Task"/>.</returns>
    private static async Task ExecuteContextOperationAsync<T>(this WebApplication app, Func<T, Task> operation)
        where T : DbContext
    {
        await using var context = app.Services.CreateAsyncScope();
        using var dbContext = context.ServiceProvider.GetService<T>()
            ?? throw new InvalidOperationException($"DbContext of type {typeof(T).GetReadableName()} is not registered in the service provider.");
        await operation(dbContext);
    }

    /// <summary>
    /// Execute operation with a <see cref="DbContext"/> from the service provider and return its result.
    /// </summary>
    /// <typeparam name="T">Type of the <see cref="DbContext"/>.</typeparam>
    /// <typeparam name="TResult">Type of the result of the operation.</typeparam>
    /// <param name="app">The <see cref="WebApplication"/> where the <see cref="DbContext"/> is located.</param>
    /// <param name="operation">The operation to execute.</param>
    /// <returns>The result of <paramref name="operation"/>.</returns>
    private static async Task<TResult> ExecuteContextOperationAsync<T, TResult>(this WebApplication app, Func<T, Task<TResult>> operation)
        where T : DbContext
    {
        await using var context = app.Services.CreateAsyncScope();
        using var dbContext = context.ServiceProvider.GetService<T>()
            ?? throw new InvalidOperationException($"DbContext of type {typeof(T).GetReadableName()} is not registered in the service provider.");
        return await operation(dbContext);
    }
}
