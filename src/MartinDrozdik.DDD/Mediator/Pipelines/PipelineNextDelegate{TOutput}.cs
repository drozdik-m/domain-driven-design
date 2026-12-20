namespace MartinDrozdik.DDD.Mediator.Pipelines;

/// <summary>
/// Delegate for the next step in the pipeline.
/// </summary>
/// <typeparam name="TOutput">Output of the next step.</typeparam>
/// <param name="cancellationToken">Cancellation token.</param>
/// <returns>The output of the next pipeline phase.</returns>
public delegate Task<TOutput> PipelineNextDelegate<TOutput>(CancellationToken cancellationToken);
