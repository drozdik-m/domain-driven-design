using FluentValidation;
using MartinDrozdik.DDD.Exceptions;
using MartinDrozdik.DDD.Web.Middlewares.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MartinDrozdik.DDD.Web.Middlewares;

/// <summary>
/// Extensions for <see cref="IServiceCollection"/>.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds problem details and exception handlers to the service collection.
    /// Dont forget to add <see cref="ExceptionHandlerExtensions.UseExceptionHandler(IApplicationBuilder)"/>.
    /// Handles:
    /// <list type="bullet">
    /// <item><see cref="BusinessRuleValidationException"/></item>
    /// <item><see cref="BusinessNotFoundException"/></item>
    /// <item><see cref="BusinessConflictException"/> and EF Core's concurrency exception, see <see cref="BusinessConflictExceptionHandler"/></item>
    /// <item><see cref="BusinessRuleException"/></item>
    /// <item><see cref="ValidationException"/></item>
    /// <item>An unreachable database, see <see cref="DatabaseUnavailableExceptionHandler"/></item>
    /// <item><see cref="Exception"/></item>
    /// </list>
    /// </summary>
    /// <param name="serviceCollection">The <see cref="IServiceCollection"/> to extend.</param>
    /// <returns>Updated <see cref="IServiceCollection"/>.</returns>
    public static IServiceCollection AddAppErrorHandling(this IServiceCollection serviceCollection)
    {
        return serviceCollection.AddProblemDetails()
            .AddExceptionHandler<BusinessRuleValidationExceptionHandler>()
            .AddExceptionHandler<BusinessNotFoundExceptionHandler>()
            .AddExceptionHandler<BusinessConflictExceptionHandler>()
            .AddExceptionHandler<ValidationExceptionHandler>()
            .AddExceptionHandler<DatabaseUnavailableExceptionHandler>()
            .AddExceptionHandler<GlobalExceptionHandler>();
    }

    /// <summary>
    /// Adds an <see cref="IDatabaseUnavailableDetector"/> that <see cref="DatabaseUnavailableExceptionHandler"/> asks.
    /// </summary>
    /// <typeparam name="TDetector">The detector, registered as a singleton.</typeparam>
    /// <param name="serviceCollection">The <see cref="IServiceCollection"/> to extend.</param>
    /// <returns>Updated <see cref="IServiceCollection"/>.</returns>
    public static IServiceCollection AddDatabaseUnavailableDetector<TDetector>(this IServiceCollection serviceCollection)
        where TDetector : class, IDatabaseUnavailableDetector
    {
        serviceCollection.TryAddEnumerable(ServiceDescriptor.Singleton<IDatabaseUnavailableDetector, TDetector>());

        return serviceCollection;
    }
}
