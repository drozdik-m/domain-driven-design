namespace MartinDrozdik.DDD.Mediator.Pipelines;

/// <summary>
/// Delegate for the next step in the pipeline.
/// </summary>
/// <param name="cancellationToken">Cancellation token.</param>
/// <returns><see cref="Task"/>.</returns>
public delegate Task PipelineNextDelegate(CancellationToken cancellationToken);
