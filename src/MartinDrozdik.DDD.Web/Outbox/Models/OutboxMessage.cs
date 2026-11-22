using System.Diagnostics;
using System.Linq.Expressions;
using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Extensions;
using MartinDrozdik.DDD.Outbox;
using Microsoft.EntityFrameworkCore;

namespace MartinDrozdik.DDD.Web.Outbox.Models;

/// <summary>
/// A message stored in the EF outbox table, written within a transaction along domain changes.
/// Delivered afterwards by the <see cref="IOutboxProcessor{TDbContext}"/>.
/// </summary>
/// <remarks>
/// <para>
/// All instants are UTC <see cref="DateTime"/> rather than <see cref="DateTimeOffset"/> because not all
/// Entity Framework Core providers can translate relational comparisons of <see cref="DateTimeOffset"/>,
/// and comparing <see cref="AvailableAt"/> is the core of every dispatcher query.
/// </para>
/// </remarks>
[DebuggerDisplay("{MessageType} ({Id})")]
public class OutboxMessage
{
    /// <summary>
    /// The maximum number of characters of <see cref="LastError"/>. Longer errors are truncated.
    /// </summary>
    public const int LastErrorMaxLength = 2000;

    /// <summary>
    /// Initializes a new instance of the <see cref="OutboxMessage"/> class.
    /// Used by Entity Framework Core only, see <see cref="Create"/>.
    /// </summary>
    /// <remarks>
    /// Protected and unsealed, so a context with lazy-loading proxies can map it.
    /// </remarks>
    protected OutboxMessage()
    {
    }

    /// <summary>
    /// Gets the identity of the message.
    /// </summary>
    /// <remarks>
    /// Version 7 GUID.
    /// </remarks>
    public Guid Id { get; private set; } = Guid.CreateVersion7();

    /// <summary>
    /// Gets the type of the message, used to find the handler that delivers it.
    /// </summary>
    public OutboxMessageType MessageType { get; private set; } = OutboxMessageType.Empty;

    /// <summary>
    /// Gets the serialized body of the message.
    /// </summary>
    public OutboxPayload Payload { get; private set; } = OutboxPayload.s_empty;

    /// <summary>
    /// Gets the UTC instant the message was enqueued.
    /// </summary>
    public DateTime OccurredAt { get; private set; }

    /// <summary>
    /// Gets the UTC instant from which the message may be dispatched.
    /// Equal to <see cref="OccurredAt"/> unless a later instant is given on enqueue, a postponement moves it (<see cref="Postpone"/>),
    /// or a failed attempt pushes it forward by a retry delay (<see cref="MarkRetrying"/>).
    /// </summary>
    public DateTime AvailableAt { get; private set; }

    /// <summary>
    /// Gets the UTC instant the message was delivered, or null while it is still pending.
    /// </summary>
    public DateTime? ProcessedAt { get; private set; }

    /// <summary>
    /// Gets the UTC instant the message was dead-lettered, or null while it may still be retried.
    /// A dead-lettered message is never dispatched again.
    /// </summary>
    public DateTime? FailedAt { get; private set; }

    /// <summary>
    /// Gets the number of delivery attempts started so far.
    /// </summary>
    /// <remarks>
    /// Counted when the message is claimed -> unfinished runs (cancelled, timed out, or its process stopped) also count.
    /// A reservation alone does not count, see <see cref="ReservedUntil"/>.
    /// </remarks>
    public int Attempts { get; private set; }

    /// <summary>
    /// Gets the error of the most recent failed attempt, truncated to <see cref="LastErrorMaxLength"/>.
    /// </summary>
    /// <remarks>
    /// Written by <see cref="Options.OutboxOptions{TDbContext}.ErrorFormatter"/>: the type and the message of the exception by default.
    /// </remarks>
    public string? LastError { get; private set; }

    /// <summary>
    /// Gets the identity of the processor run currently holding the message (reserved or claimed), or null when it is free.
    /// </summary>
    public Guid? ClaimedBy { get; private set; }

    /// <summary>
    /// Gets the UTC instant the current claim expires.
    /// Once it passes, another processor may take the message (even though <see cref="ClaimedBy"/> is not null).
    /// Prevents crashed processors from blocking a message indefinitely.
    /// </summary>
    public DateTime? ClaimedUntil { get; private set; }

    /// <summary>
    /// Gets the UTC instant the reservation of the message expires, or null when it is not reserved.
    /// </summary>
    /// <remarks>
    /// A processor run reserves its whole batch up front, so other processors read past it.
    /// A reservation holds a slot in the batch, not an attempt: <see cref="Attempts"/>, <see cref="ClaimedUntil"/> and <see cref="ConcurrencyStamp"/> stay as they were until the run claims the message.
    /// Once it passes, another processor may take the message, even tho its still in the batch being processed by the reserving run.
    /// </remarks>
    public DateTime? ReservedUntil { get; private set; }

    /// <summary>
    /// Gets the optimistic concurrency token.
    /// It is what makes claiming safe - two processors racing for the same message both write a
    /// lease, and the loser is rejected with a <see cref="DbUpdateConcurrencyException"/>.
    /// </summary>
    /// <remarks>
    /// A reservation does not change it, so a ticket still removes or postpones a message until it is claimed.
    /// </remarks>
    public Guid ConcurrencyStamp { get; private set; } = Guid.CreateVersion7();

    /// <summary>
    /// Gets a value indicating whether the message is still pending: neither delivered nor dead-lettered.
    /// </summary>
    internal bool IsPending => ProcessedAt is null && FailedAt is null;

    /// <summary>
    /// Creates a message.
    /// </summary>
    /// <param name="messageType">The type of the message.</param>
    /// <param name="payload">The serialized body of the message.</param>
    /// <param name="occurredAtUtc">The UTC time the message was enqueued.</param>
    /// <param name="availableAtUtc">The UTC time from which it may be delivered, or null for at once.</param>
    /// <returns>The new message.</returns>
    public static OutboxMessage Create(OutboxMessageType messageType, OutboxPayload payload, DateTime occurredAtUtc, DateTime? availableAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        ArgumentNullException.ThrowIfNull(payload);

        var result = new OutboxMessage
        {
            Id = Guid.CreateVersion7(),
            MessageType = messageType,
            Payload = payload,
            OccurredAt = occurredAtUtc,
            AvailableAt = availableAtUtc ?? occurredAtUtc,
        };

        result.RotateConcurrencyStamp();
        return result;
    }

    /// <summary>
    /// Issues the ticket for this message version.
    /// </summary>
    /// <returns>The ticket.</returns>
    public OutboxTicket ToTicket() => new(Id, ConcurrencyStamp);

    /// <summary>
    /// Takes a lease on the message so no other processor delivers it concurrently, and increments the attempt count.
    /// </summary>
    /// <remarks>
    /// The lease replaces any reservation.
    /// </remarks>
    /// <param name="claimId">The identity of the claiming processor.</param>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="leaseDuration">How long the claim is honoured before the message may be taken again.</param>
    public void Claim(Guid claimId, DateTime nowUtc, TimeSpan leaseDuration)
    {
        EnsurePending(nameof(Claim));

        Attempts++;
        ClaimedBy = claimId;
        ClaimedUntil = nowUtc + leaseDuration;
        ReservedUntil = null;
        RotateConcurrencyStamp();
    }

    /// <summary>
    /// Marks the message as delivered. It is never dispatched again.
    /// </summary>
    /// <param name="nowUtc">The current UTC time.</param>
    public void MarkProcessed(DateTime nowUtc)
    {
        EnsurePending(nameof(MarkProcessed));

        ProcessedAt = nowUtc;
        LastError = null;
        ReleaseClaim();
        RotateConcurrencyStamp();
    }

    /// <summary>
    /// Records a failed attempt and schedules the next one.
    /// </summary>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="delay">How long to wait before the message becomes available again.</param>
    /// <param name="error">The error of the failed attempt.</param>
    public void MarkRetrying(DateTime nowUtc, TimeSpan delay, string error)
    {
        EnsurePending(nameof(MarkRetrying));

        AvailableAt = nowUtc + delay;
        LastError = error.Truncate(LastErrorMaxLength);
        ReleaseClaim();
        RotateConcurrencyStamp();
    }

    /// <summary>
    /// Dead-letters the message. It is never dispatched again and stays in the table for inspection.
    /// </summary>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="error">The error of the final attempt.</param>
    public void MarkFailed(DateTime nowUtc, string error)
    {
        EnsurePending(nameof(MarkFailed));

        FailedAt = nowUtc;
        LastError = error.Truncate(LastErrorMaxLength);
        ReleaseClaim();
        RotateConcurrencyStamp();
    }

    /// <summary>
    /// Builds the filter of the messages that are due: pending, with <see cref="AvailableAt"/> reached.
    /// </summary>
    /// <remarks>
    /// Says nothing about who holds the message, see <see cref="IsFree"/>.
    /// </remarks>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <returns>The filter, translatable to SQL.</returns>
    internal static Expression<Func<OutboxMessage, bool>> IsDue(DateTime nowUtc)
        => m => m.ProcessedAt == null &&
            m.FailedAt == null &&
            m.AvailableAt <= nowUtc;

    /// <summary>
    /// Builds the filter of the messages held by no processor, neither claimed nor reserved.
    /// </summary>
    /// <remarks>
    /// Says nothing about whether the message is due, see <see cref="IsDue"/>.
    /// </remarks>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="clockSkewTolerance">How far the clocks of two processors may differ.</param>
    /// <returns>The filter, translatable to SQL.</returns>
    internal static Expression<Func<OutboxMessage, bool>> IsFree(DateTime nowUtc, TimeSpan clockSkewTolerance)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(clockSkewTolerance, TimeSpan.Zero);

        var expiredBefore = nowUtc - clockSkewTolerance;
        return m => (m.ClaimedUntil == null || m.ClaimedUntil < expiredBefore) &&
            (m.ReservedUntil == null || m.ReservedUntil < expiredBefore);
    }

    /// <summary>
    /// Tells whether a processor run still holds its reservation of the message.
    /// </summary>
    /// <param name="claimId">The identity of the processor run.</param>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <returns>True when the reservation stands, false when it expired or belongs to another run.</returns>
    internal bool IsReservedBy(Guid claimId, DateTime nowUtc)
        => ClaimedBy == claimId && ReservedUntil > nowUtc;

    /// <summary>
    /// Tells whether the last attempt was cut short and was the last one the retries allow.
    /// </summary>
    /// <remarks>
    /// A special situation where we need to clean up the abandoned message.
    /// </remarks>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="retryCount">How many attempts may follow the first one.</param>
    /// <returns>True when the message must not be attempted again, else false.</returns>
    internal bool IsAbandonedWithoutRetry(DateTime nowUtc, int retryCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(retryCount);

        return ClaimedUntil < nowUtc && Attempts > retryCount;
    }

    /// <summary>
    /// Moves the delivery of the message.
    /// </summary>
    /// <remarks>
    /// The new time replaces the old one and may be earlier.
    /// </remarks>
    /// <param name="availableAtUtc">The new UTC time from which it may be delivered.</param>
    internal void Postpone(DateTime availableAtUtc)
    {
        EnsurePending(nameof(Postpone));

        AvailableAt = availableAtUtc;
        RotateConcurrencyStamp();
    }

    /// <summary>
    /// Throws when the message has already reached a terminal state.
    /// </summary>
    /// <param name="operation">The name of the attempted operation, reported in the error.</param>
    private void EnsurePending(string operation)
    {
        if (IsPending)
        {
            return;
        }

        var state = ProcessedAt is not null ? "processed" : "dead-lettered";
        throw new ErrorBuilder()
            .WithCode("OutboxMessageNotPending")
            .WithMessage($"Cannot {operation} outbox message {Id} because it is already {state}.")
            .WithDetail(nameof(MessageType), MessageType.Key)
            .WithDetail("Operation", operation)
            .BuildValidationException();
    }

    /// <summary>
    /// Frees the message so another processor may take it.
    /// </summary>
    private void ReleaseClaim()
    {
        ClaimedBy = null;
        ClaimedUntil = null;
        ReservedUntil = null;
    }

    /// <summary>
    /// Changes the concurrency token so a competing write of the same row is rejected.
    /// </summary>
    private void RotateConcurrencyStamp() => ConcurrencyStamp = Guid.CreateVersion7();
}
