---
description: Use when setting up or configuring MartinDrozdik.DDD.Web — AddAppServices, UseAppMiddlewares, EF Core setup with AddAppDbContext, health checks, OpenTelemetry, error handling middleware, DddDbContext, recurring background tasks with AddRecurringTask, the transactional outbox with AddOutbox/IOutbox<TContext>/IOutboxMessage, reverse proxy, or HTTP client resilience.
---

You are an expert in the **MartinDrozdik.DDD.Web** library. Generate correct ASP.NET Core infrastructure setup using its specific APIs.

## Request

$ARGUMENTS

---

**Every module is optional.** `AddAppServices()` / `UseAppMiddlewares()` register all of them as a bundle; call individual extension methods to include only what you need.

Install: `dotnet add package MartinDrozdik.DDD.Web`

---

## Endpoint results: `TypedResults`, never `Results`

Always write `TypedResults.Ok(...)`, `TypedResults.NotFound()`, `TypedResults.Problem(...)`,
`TypedResults.ValidationProblem(...)` — in minimal API endpoints, in `IExceptionHandler`
implementations, and anywhere else an `IResult` is produced.

**Never use the static `Results` class.** It clashes with the `MartinDrozdik.DDD.Results` namespace.
`TypedResults` is the right call regardless: it returns concrete types.

```csharp
// Do
return TypedResults.Ok(invoice);
return TypedResults.NotFound();
return TypedResults.Problem(
    detail: message,
    statusCode: StatusCodes.Status500InternalServerError);

// Don't — does not compile under a MartinDrozdik.DDD.* namespace
return Results.Ok(invoice);
```

MVC controllers are unaffected: `ControllerBase.Ok()`, `NotFound()`, `Problem()` and `ActionResult<T>` are
instance members, not the static `Results` class, so they keep working as written.

---

## Quick start

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.AddAppServices(); // logging, error handling, OpenAPI, health checks, OTEL, HTTP resilience

var app = builder.Build();
app.UseAppMiddlewares();

await app.RunAsync();
```

Opt out of individual modules:

```csharp
builder.AddAppServices(WebApplicationOptions.Default with
{
    UseStaticFilePathProvider = false,
});
```

---

## Modules

### Validated Options

At `MartinDrozdik.DDD.Options` — use the `ddd-options` skill. This package adds only:

```csharp
builder.WebHost.SetOption<InvoiceOptions>(e => e.DefaultName, "Invoice"); // strongly-typed UseSetting
```

### Error Handling

Converts DDD exceptions to RFC 7807 HTTP responses. Domain layer throws; middleware translates. No HTTP concerns in business logic.

| Exception | HTTP status | Handler |
|---|---|---|
| `BusinessRuleValidationException` | 400 Bad Request | `BusinessRuleValidationExceptionHandler` |
| `BusinessNotFoundException` | **404 Not Found** | `BusinessNotFoundExceptionHandler` |
| `BusinessConflictException` | **409 Conflict** | `BusinessConflictExceptionHandler` |
| `DbUpdateConcurrencyException` (EF Core, anywhere in the inner-exception chain) | **409 Conflict**, `code: "Conflict"`, generic message | `BusinessConflictExceptionHandler` |
| `ValidationException` (FluentValidation) | 400 Bad Request | `ValidationExceptionHandler` |
| `BusinessRuleException` | 500 Internal Server Error | `GlobalExceptionHandler` (no dedicated handler) |
| Database cannot be reached (`RetryLimitExceededException` or an `IDatabaseUnavailableDetector` match, anywhere in the inner-exception chain) | 503 Service Unavailable + `Retry-After: 5` | `DatabaseUnavailableExceptionHandler` |
| Anything else | 500 Internal Server Error | `GlobalExceptionHandler` |

For a conflict under your own code, catch the `DbUpdateConcurrencyException` and throw
`new ErrorBuilder()...WithCause(exception).BuildConflictException()` instead.

`DbException.IsTransient` is ignored on purpose: Npgsql sets it for deadlocks and serialization failures, which are
not an unreachable database. Register a detector that matches only your provider's connection errors:
`builder.Services.AddDatabaseUnavailableDetector<SqlServerUnavailableDetector>()`.

Handlers are tried in that order, so the `BusinessRuleException` subclasses must be registered ahead of
the base type — `AddAppErrorHandling()` already does this.

A `BusinessRuleException` with a `Code` gets a `code` member (`ExceptionHandler.CodeExtension`) in its problem
details, so clients branch on it without parsing messages. A FluentValidation `ValidationException` answers
`code: "InvalidObject"`, with each failure's message under its property in `errors` and the failures' codes under
`errors.Code`.

Development responses add stack traces and exception details. Outside Development, `GlobalExceptionHandler`
replaces the message of an unexpected exception with a generic text. A `BusinessRuleException` keeps its message
in every environment, so write that message for the client.

```csharp
builder.Services.AddAppErrorHandling();
// ...
app.UseExceptionHandler();
```

### EF Core / Database

```json
{
  "App": {
    "Database": {
      "ConnectionString": "Data Source=app.db"
    }
  }
}
```

```csharp
// Auto-binds connection string from App:Database:ConnectionString
builder.AddAppDbContext<YourDbContext>((options, dbBuilder) =>
{
    dbBuilder.UseSqlite(options.ConnectionString);
});

// Manual configuration (no DatabaseOptions binding)
builder.AddAppDbContext<YourDbContext>(dbBuilder =>
{
    dbBuilder.UseSqlServer(connectionString);
});

// With DatabaseOptions *and* the scope's IServiceProvider — for interceptors resolved from DI
builder.AddAppDbContext<YourDbContext>((options, provider, dbBuilder) =>
{
    dbBuilder.UseSqlite(options.ConnectionString);
    dbBuilder.AddInterceptors(provider.GetRequiredService<OutboxTaskTriggerInterceptor<YourDbContext>>());
});
```

Dev: sensitive data logging + detailed errors. Production: neither.

```csharp
await app.EnsureCreatedDatabaseAsync<YourDbContext>();  // ensure DB exists
await app.EnsureMigratedDatabaseAsync<YourDbContext>(); // run pending migrations
await app.EnsureDeletedDatabaseAsync<YourDbContext>();  // drop it (tests / local reset)
```

### DddDbContext

Extend `DddDbContext` when you need lifecycle hooks on EF Core `SaveChanges`. It wires **three** overridable
hooks through every `SaveChanges`/`SaveChangesAsync` overload, each receiving the matching changed entries:

| Hook | Receives |
|---|---|
| `OnAggregatesSave` | entries whose type is an `IAggregateRoot<T>` |
| `OnDomainEntitiesSave` | entries whose type is an `IDomainEntity<T>` |
| `OnObjectsSave` | every changed entry, whatever it is |

A hook is skipped entirely when its set is empty. Entries come from `ChangeTracker.Entries()`, so they include
`Unchanged` ones — always filter on `EntityState` inside the hook, as below.

```csharp
public class InvoiceDbContext(DbContextOptions options, TimeProvider timeProvider)
    : DddDbContext(options)
{
    private const string CreatedAtPropertyName = "CreatedAt";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InvoiceDbContext).Assembly);

        foreach (var entityType in modelBuilder.Model.GetAggregateRoots())
        {
            modelBuilder.Entity(entityType.ClrType)
                        .Property<DateTimeOffset>(CreatedAtPropertyName);
        }
    }

    protected override void OnAggregatesSave(IEnumerable<EntityEntry> entityEntries)
    {
        base.OnAggregatesSave(entityEntries);
        var now = timeProvider.GetUtcNow();
        foreach (var entry in entityEntries.Where(e => e.State == EntityState.Added))
            entry.Property(CreatedAtPropertyName).CurrentValue = now;
    }
}
```

### Health Checks

`MapAppHealthChecks()` maps three endpoints under the `/health` prefix (`WebApplicationExtensions.HealthPathPrefix`):

| Endpoint | Runs |
|---|---|
| `/health/live` | checks tagged `live` — includes the built-in `"self"` check |
| `/health/ready` | checks tagged `ready` |
| `/health` | every registered check |

```csharp
builder.AddAppHealthChecks();

builder.AddAppHealthChecks(checks =>
{
    checks.AddDbContextCheck<YourDbContext>();
});

app.MapAppHealthChecks();
```

`MapAppHealthChecks()` returns the `RouteGroupBuilder` holding all three endpoints, so conventions apply to every one
of them. It adds no authorization metadata of its own: under a fallback policy that requires sign-in, probes get 401.

- `UseAppMiddlewares()` adds `AllowAnonymous()` to the group unless `WebApplicationOptions.AnonymousHealthChecks`
  is `false`. Probes carry no credentials, and the default response is only `Healthy`, `Degraded` or `Unhealthy`.
- An app that composes its pipeline by hand maps them itself and decides:

```csharp
app.MapAppHealthChecks().AllowAnonymous();
```

The request-timeout policy name is `WebApplicationExtensions.HealthChecksTimeoutPolicy` (`"HealthChecks"`).

### Recurring Tasks

Background work on a schedule, without writing a `BackgroundService`. Implement `IRecurringTask` and register it:

```csharp
public class CleanupTask(InvoiceDbContext context, ILogger<CleanupTask> logger) : IRecurringTask
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // one iteration; respect the token and return promptly when it is cancelled
    }
}

builder.AddRecurringTask<CleanupTask>(options =>
{
    options.InitialDelay = TimeSpan.FromSeconds(30);
    options.Period = TimeSpan.FromMinutes(10);
    options.Timeout = TimeSpan.FromMinutes(2);
});
```

The task is registered **scoped** and resolved from a fresh DI scope every iteration, so a `DbContext` can be
constructor-injected as usual. A failing iteration is logged and the loop carries on.

`RecurringTaskOptions<TTask>` — configured in code only, there is **no configuration-binding overload**:

| Property | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | Read once at startup. A disabled task never starts and cannot be triggered. |
| `InitialDelay` | `TimeSpan.Zero` | Wait after startup before the first iteration. |
| `Period` | `5 min` | Gap measured from when the **previous iteration finished**, so iterations never overlap and cannot back up. |
| `Timeout` | `null` | Cancels the iteration's token and logs a warning when it elapses; the loop continues once the iteration returns (no overlap, so a task ignoring its token holds up the loop). |
| `RunBetween` | `null` | `RecurringTaskTimeWindow(From, To)` of local time, `From` inclusive, `To` exclusive, may wrap past midnight (`22:00–04:00`). Checked before each iteration; outside it the loop waits right until `From`. |
| `MaxRunsPerDay` | `null` | Cap on started iterations per day (failed ones count). Once reached, the loop waits until the next day, which starts at `RunBetween.From` or midnight. **In-memory counter only** — resets on restart, per instance. |

Both rules apply to triggers too: a trigger outside the window or over the limit is served at the next allowed moment. Once a night: `RunBetween = new(new(2, 0), new(4, 0))`, `MaxRunsPerDay = 1`, `Period = TimeSpan.FromMinutes(30)`. Stricter or persistent schedules → Quartz.NET.

To run a task off-schedule, inject `IRecurringTaskTrigger<TTask>` anywhere — a controller, a handler, another task:

```csharp
public class InvoicesController(IRecurringTaskTrigger<CleanupTask> trigger) : ControllerBase
{
    [HttpPost("cleanup")]
    public IActionResult Cleanup()
    {
        trigger.Trigger();  // returns immediately
        return Accepted();
    }
}
```

`Trigger()` is non-blocking and **coalescing**: while an iteration is pending or running, further calls collapse
into the one pending request, and a request raised mid-iteration is honoured after it finishes.

`services.RemoveRecurringTasks()` strips every recurring-task loop while leaving other hosted services and the
tasks themselves registered. Integration tests get this for free — see the `ddd-testing` skill.

### Outbox

A transactional outbox over the same `DbContext` as your aggregates: the message row and the aggregate change
are written by **one** `SaveChangesAsync`, so a side effect can never be half-done. A background loop delivers
afterwards, at least once. **Every context has an outbox of its own** — its own table, message types, options,
processor, dispatch task, trigger and health check.

Use it whenever a handler both changes state and causes something outside the database (email, webhook, another
service). Not for work that is purely inside the same transaction.

**Contracts live in the core package** (`MartinDrozdik.DDD.Outbox`): `IOutbox<TContext>`, `IOutboxMessage`,
`IOutboxMessageHandler<T>`, `OutboxMessageType`, `OutboxException`. Everything else — storage, engine, options,
health check — is `MartinDrozdik.DDD.Web.Outbox`. A business-layer handler therefore only needs `MartinDrozdik.DDD`.

```csharp
// The message: a plain serializable record. Everything must round-trip through System.Text.Json.
public sealed record InvoiceDraftedMessage(Guid InvoiceId, string InvoiceNumber, string Recipient) : IOutboxMessage
{
    public static OutboxMessageType MessageType => "invoice.drafted.v1";
}

// The handler: resolved from a fresh DI scope per message. No try/catch, no bookkeeping — throwing means "retry".
public class InvoiceDraftedMessageHandler(IEmailSender sender) : IOutboxMessageHandler<InvoiceDraftedMessage>
{
    public Task HandleAsync(InvoiceDraftedMessage message, CancellationToken cancellationToken)
        => sender.SendAsync(message.Recipient, $"Invoice {message.InvoiceNumber} is ready.", cancellationToken);
}
```

Four pieces of wiring, all required except where noted:

```csharp
// 1. Map the table into the context that owns the aggregates — same DB, same transaction.
//    The table name is required: two contexts sharing a database need two names (or schemas).
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    modelBuilder.ApplyConfigurationsFromAssembly(typeof(InvoiceDbContext).Assembly);
    modelBuilder.AddOutbox("OutboxMessage");        // or AddOutbox(new TableName("Messages", "outbox"))
}

// 2. The outbox of the context + every message type of it. Once per context.
builder.AddOutbox<InvoiceDbContext>(
    outboxOptions => outboxOptions.BatchSize = 50,   // drop this argument for the defaults
    config => config
        .WithMessage<InvoiceDraftedMessage, InvoiceDraftedMessageHandler>()
        .WithMessage<InvoicePaidMessage, InvoicePaidMessageHandler>());

// 3. The schedule — what plugs the delivery in. Skip it in an app that only enqueues (a worker with the identical
//    AddOutbox delivers), or when driving IOutboxProcessor<InvoiceDbContext> from Quartz.NET/Hangfire/cron yourself.
builder.AddOutboxDispatchRecurringTask<InvoiceDbContext>(schedule =>
{
    schedule.InitialDelay = TimeSpan.FromSeconds(10);
    schedule.Period = TimeSpan.FromSeconds(30);
});

// 3b. Optional: delete delivered messages after a week, scheduled apart from delivery. Without it they are kept forever.
//     Skip the task to call IOutboxRetention<InvoiceDbContext>.ApplyAsync from your own scheduler.
builder.AddOutboxRetention<InvoiceDbContext>(retention => retention.Retention = TimeSpan.FromDays(7));
builder.AddOutboxRetentionRecurringTask<InvoiceDbContext>(schedule => schedule.Period = TimeSpan.FromHours(1));

// 4. Optional: dispatch right after the commit instead of at the next poll
builder.AddAppDbContext<InvoiceDbContext>((options, provider, dbBuilder) =>
{
    dbBuilder.UseSqlite(options.ConnectionString);
    dbBuilder.AddInterceptors(provider.GetRequiredService<OutboxTaskTriggerInterceptor<InvoiceDbContext>>());
});
```

Enqueue from the command handler (or anywhere else inside the transaction) and let the existing save commit it:

```csharp
public class CreateInvoiceDraftCommandHandler(InvoiceDbContext context, IOutbox<InvoiceDbContext> outbox)
    : ICommandHandler<CreateInvoiceDraftCommand, InvoiceId>
{
    public async Task<InvoiceId> HandleAsync(CreateInvoiceDraftCommand command, CancellationToken cancellationToken)
    {
        var invoice = Invoice.CreateDraft(issuer, recipient, invoiceNumber);
        await context.Invoices.AddAsync(invoice, cancellationToken);

        outbox.AddOnSave(context, new InvoiceDraftedMessage(invoice.Id.Key, invoiceNumber.ToString(), recipient.FullName));

        await context.SaveChangesAsync(cancellationToken);   // aggregate + message, both or neither
        return invoice.Id;
    }
}
```

`AddOnSave()` **only tracks the row — it never saves**, and it throws `OutboxException` when the type is not registered
with the outbox of that context or the payload exceeds `MaxPayloadLength`. Never call `SaveChangesAsync` just to flush
a message. `AddOnSave(context, message, new OutboxMessageSettings { AvailableAt = later })` delivers it later.

#### Same context as the aggregate — always check

The outbox only works if the message and the aggregate are saved by **one** `SaveChangesAsync` on **one** context
instance. Getting this wrong loses messages silently. Check every time you wire or use it:

- **Registration** — `AddOutbox<TDbContext>` names the context that owns the aggregates, and `modelBuilder.AddOutbox(...)`
  is called in the `OnModelCreating` of that same context. Anything else riding on the outbox is registered over
  it too: `AddBlobs<InvoiceDbContext>` requires `AddOutbox<InvoiceDbContext>` with `WithBlobs()` called *before* it
  (otherwise it throws). `WithBlobs()` also needs an `IBlobStore` (`AddFileBlobStore`) in every app that runs that
  outbox, a worker that only delivers it included; without one the app fails at startup.
- **One outbox per context** — call `AddOutbox<TDbContext>` once per context, registering every message type of that
  context in that call. A second call for the same context throws; other contexts get outboxes of their own.
- **Handlers** — pass the outbox the context you save: `outbox.AddOnSave(context, message)`, then
  `context.SaveChangesAsync()`. A context from `IDbContextFactory` or a tenant's database works the same way. Passing
  one instance and saving another loses the message, and types cannot catch that one.
- **Several contexts** — each bounded context enqueues into its own outbox (`IOutbox<ShippingDbContext>` next to
  `ShippingDbContext`). If the aggregate lives in a context without an outbox, add one to that context; never add a
  second save on another context "for the message".
- **Shared message types** — one message + handler in a shared project, offered as an `OutboxConfig` extension
  (`config.WithEmails()`) and registered with every context that needs it. The handler is registered once; the same
  type with another handler throws.

#### Versioning the message type — always end the key with `.v1`

The key maps a stored row back to a CLR type, so **renaming it strands every existing row**. Never derive it from a
type name and never rename it; bump it instead.

```csharp
public static OutboxMessageType MessageType => "invoice.drafted.v1";   // shipped

// Breaking change (Recipient is now required) → new type, next key, both registered until the v1 rows drain
public sealed record InvoiceDraftedV2Message(Guid InvoiceId, string InvoiceNumber, string Recipient) : IOutboxMessage
{
    public static OutboxMessageType MessageType => "invoice.drafted.v2";
}

config.WithMessage<InvoiceDraftedMessage, InvoiceDraftedMessageHandler>()       // drains old rows, remove later
      .WithMessage<InvoiceDraftedV2Message, InvoiceDraftedV2MessageHandler>();
```

Adding an optional member keeps the key (an old payload still deserializes). Anything a stored v1 payload cannot
satisfy bumps it. **Write `.v1` on the very first version** — a key with no version segment has nowhere to go.

Keys are `[a-z0-9._-]` (lowercase only, an uppercase letter throws at startup), at most 100 characters. **A key means one message type
within an outbox**, and a message type has one handler across the whole application: a duplicate key in one outbox, or a
shared type with another handler, throws `OutboxException` while the container is being built.

`OutboxOptions<TDbContext>` — configured in code per context, validated on start:

| Property | Default | Meaning |
|---|---|---|
| `BatchSize` | `100` | Messages reserved (and at most delivered) per `ProcessPendingAsync` call. |
| `LeaseDuration` | `5 min` | How long the claim of a message being delivered is honoured, counted from the start of its attempt. Must exceed the slowest handler, or another processor takes the message mid-delivery. At most `MaxDuration` (365 days). |
| `ReservationDuration` | `1 min` | How long a run holds the messages of its batch it has not started. Once it passes, the rest of a slow batch goes to other processors. At most `LeaseDuration`. |
| `ClockSkewTolerance` | `1 min` | Extra time after a lease or reservation ends before another processor takes the message, because each instance reads it by its own clock. Keep it above the worst clock skew between instances; a single instance may set zero. |
| `RetryDelays` | `10s, 1m, 5m, 30m` | Backoff schedule. **List length = number of retries**; empty dead-letters on the first failure. Each delay at most `MaxDuration` (365 days). |
| `MaxPayloadLength` | `null` | Cap on serialized payload characters. `AddOnSave()` throws over it, before anything is saved. |
| `SerializerOptions` | `JsonSerializerOptions.Strict`, enums by name, non-nullable properties required | A payload that does not fit its type exactly is dead-lettered. Changing it after rows exist can make payloads unreadable. |
| `ErrorFormatter` | `OutboxErrorFormatters.FormatTypeAndMessage` | What a failed delivery writes to `LastError`. No stack trace or inner exceptions by default; the logs get the whole exception. Redact secrets your handlers may throw here. `OutboxErrorFormatters.FormatFullSensitiveDetail` stores the whole exception: non-prod or on your own risk. |

`OutboxRetentionOptions<TDbContext>` — only with `AddOutboxRetention<TDbContext>`, validated on start:

| Property | Default | Meaning |
|---|---|---|
| `Retention` | none, required | How long *delivered* messages are kept, at most `MaxRetention` (100 years). Dead-lettered ones are never deleted automatically. |
| `BatchSize` | `1000` | Rows per delete statement. It deletes chunk after chunk, so a large backlog never locks the table for long. |

Delivery semantics, worth stating in code review:

- **At-least-once — handlers must be idempotent.** A crash after the handler ran but before the row was marked
  redelivers the message.
- A run reserves its whole batch up front, so instances polling together deliver separate batches. Each message is
  then claimed with a lease plus an optimistic concurrency token, so concurrent processors and multiple instances are
  safe. `ProcessPendingAsync` returns an `OutboxBatchResult` (`Found`, `Reserved`, `Released`, `Dispatched`,
  `MayHaveMore`); the dispatch task drains a backlog in one iteration with `processor.DrainAsync(ct)`, which keeps
  calling it while `MayHaveMore`. It stops once a batch finds nothing, releases everything it found untouched, or after
  three batches in a row that reserved nothing. Call `DrainAsync` from your own scheduler too.
- Handler throws → retried on the backoff; retries exhausted → dead-lettered (`FailedAt` set), kept for inspection,
  never delivered again.
- A processor reads, claims and delivers only the message types of its own outbox. A row of a type it does not
  register is left untouched for an instance that does (rolling deploys, worker apps), and counts as `overdue` meanwhile.
- A row that cannot be read (a blank payload, or a key spelling the database matches but the key rules reject, e.g.
  uppercase under a case-insensitive collation) is dead-lettered on its own and never stops the rest of the outbox.
- An attempt cut short (shutdown, the dispatch task's `Timeout`, a crash) records no outcome, but it counts: an attempt
  is counted when it is claimed. The lease simply expires, then the message is attempted again, or dead-lettered when
  that was its last attempt.
- A handler that outlives `LeaseDuration` may run twice, because the message is taken again. Its success is recorded
  when it returns anyway, over a retry or a dead letter recorded meanwhile, and logged as a Warning.

Health check per context, reporting `pending` / `overdue` / `deadLettered`, degraded on any dead-letter or while more
messages are overdue than the threshold (scheduled messages never count), unhealthy only when the table cannot be read.
Never unhealthy over a dead letter: the table is shared, so it would pull every instance out of `/health/ready` at once.

```csharp
builder.AddAppHealthChecks(checks => checks.AddOutboxHealthCheck<InvoiceDbContext>(degradedBacklogThreshold: 1000));
// named "outbox-InvoiceDbContext", tagged "ready"; AddOutboxHealthCheck<T>(name, tags, threshold) to choose
```

Testing an outbox is in the `ddd-testing` skill — every outbox context gets an `OutboxSmokeTests<Program, TDbContext>`.

### OpenTelemetry

```csharp
builder.AddAppOpenTelemetry();
```

Configure via environment variables (compatible with Aspire out of the box):

```bash
OTEL_EXPORTER_OTLP_ENDPOINT=http://your-collector:4317
OTEL_SERVICE_NAME=your-service
OTEL_SERVICE_VERSION=1.0.0
```

Health check requests are excluded from traces automatically.

### Reverse Proxy

```csharp
app.IsBehindProxy(); // processes X-Forwarded-* headers (nginx, YARP, etc.)
```

### Redirects

Old URLs of a previous site, registered on the builder (`MartinDrozdik.DDD.Web.Redirects`):

```csharp
builder
    .AddPermanentRedirect("/contact.html", "/")                        // 301
    .AddPermanentRedirect(new Redirect("/about-us.html", "/about"))    // 301
    .AddTemporaryRedirect("/blog", "https://blog.example.com/");       // 302

app.UseAppMiddlewares();
app.UseRedirects();    // required; the redirects run where you call it, e.g. before UseStaticFiles()
```

Without `app.UseRedirects()` the registered redirects do nothing. The old path matches ignoring
case and must not contain `?` or `#`. The target is a `/` path (prefixed with the path base) or an absolute
`http`/`https` URL; it receives the request's query string when it has none of its own. A duplicate old path or a
redirect to itself throws at startup.

### HTTP Client Resilience

```csharp
builder.Services.AddHttpClientResilience(); // default retry + timeout policies
```

### Static File Path Provider

Cache-busting via query string versioning. Inject `IStaticFilePathProvider`:

```csharp
provider.PathTo("app.js");
// Development: "app.js?version=<unix-timestamp>"  — busts on every request
// Production:  "app.js?version=1.2.3"             — busts on deploy
```

```json
{
  "App": {
    "StaticFileVersioning": { "Version": "1.2.3" }
  }
}
```

`Version` is required in **every** environment, including Development, even though the development provider
ignores it and stamps a timestamp instead. Use `AddIdentityStaticFilePathProvider()` for a no-op provider that
returns the path unchanged.

### Smaller pieces

```csharp
builder.AddAppLogging(LogLevel.Debug);   // defaults to Information
```

Adds console logging everywhere, plus debug output and full HTTP request logging in Development and Testing.

`AddAppServices()` calls this for you at the default level; call it directly only to change the level or when
composing modules individually.

The library adds a `"Testing"` environment alongside the built-in three, which is what the testing package runs
apps under:

```csharp
if (app.Environment.IsTesting()) { ... }   // MartinDrozdik.DDD.Web.Environments
AppEnvironments.Testing                     // the "Testing" string constant
```

OpenAPI schema naming, for when generic or nested types produce collisions:

```csharp
builder.Services.AddAppOpenApi(options => options.ParentDeclarationSchemaIds());
builder.Services.AddAppOpenApi(options => options.CustomSchemaIds(type => type.Name));
```

EF Core model introspection by DDD role, useful in `OnModelCreating` for role-wide conventions:

```csharp
modelBuilder.Model.GetAggregateRoots();   // IEnumerable<IMutableEntityType>
modelBuilder.Model.GetDomainEntities();
```

## Reference

[Demo project](https://github.com/drozdik-m/domain-driven-design/tree/main/src/MartinDrozdik.DDD.Demo) — Program.cs for full startup wiring, Context/ for DddDbContext examples.
