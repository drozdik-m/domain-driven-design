namespace MartinDrozdik.DDD.Web.Middlewares.Exceptions;

/// <summary>
/// Tells <see cref="DatabaseUnavailableExceptionHandler"/> that an exception means the database cannot be reached.
/// <para>
/// Implement it for the connection errors of your provider, for example SQL Server error numbers or PostgreSQL SQL states.
/// Match connection failures only, not concurrency conflicts such as deadlocks.
/// Register it with <see cref="ServiceCollectionExtensions.AddDatabaseUnavailableDetector{TDetector}"/>.
/// </para>
/// </summary>
/// <example>
/// <code>
/// public sealed class SqlServerUnavailableDetector : IDatabaseUnavailableDetector
/// {
///     private static readonly HashSet&lt;int&gt; ConnectionErrorNumbers = [-2, 53, 4060, 18456, 40613];
///
///     public bool IsUnavailable(Exception exception)
///         =&gt; exception is SqlException sql
///             &amp;&amp; sql.Errors.Cast&lt;SqlError&gt;().Any(error =&gt; ConnectionErrorNumbers.Contains(error.Number));
/// }
/// </code>
/// </example>
public interface IDatabaseUnavailableDetector
{
    /// <summary>
    /// Whether <paramref name="exception"/> itself means the database cannot be reached.
    /// <para>
    /// The handler calls it for every exception in the <see cref="Exception.InnerException"/> chain,
    /// so it does not need to look into inner exceptions.
    /// </para>
    /// </summary>
    /// <param name="exception">One exception of the chain.</param>
    /// <returns><see langword="true"/> when the database cannot be reached.</returns>
    bool IsUnavailable(Exception exception);
}
