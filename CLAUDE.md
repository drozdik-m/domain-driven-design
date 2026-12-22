# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

Planned improvements, known bugs, and open questions are tracked per package in [ROADMAP.md](./ROADMAP.md). Consult and update it when working on review findings.

## Code reviews & ROADMAP

[ROADMAP.md](./ROADMAP.md) is the single source of truth for review findings. It has one chapter per NuGet package (`MartinDrozdik.DDD`, `MartinDrozdik.DDD.Options`, `MartinDrozdik.DDD.Web`, `MartinDrozdik.DDD.Testing`), each split into categories: **Bugs**, **Design**, **Dependency issues**, **NuGet split**, **Minor**, **Tests**, and a **Notes (keep doing)** list.

When **doing a code review** of a package:

- Review code detail *and* overall cohesive design / alignment with DDD ideas. Consult `README.md`, the package's own `README.md`, and the `src/MartinDrozdik.DDD.Demo/` reference app for intended usage.
- Record findings as checklist items under the matching package chapter and category. Each item: a **bold one-line title**, then the specifics with `file:line` references and a suggested fix. Add wins to **Notes (keep doing)**.

When **fixing a ROADMAP item**:

- Implement the fix, add/adjust a test that guards against regression where it makes sense, and run the relevant tests.
- **Closing an item is just ticking its checkbox** — change `- [ ]` to `- [x]` in ROADMAP.md (optionally append a short `**Fixed:** …` note). Do not delete the item.

## Build & Test

Solution file: `src/MartinDrozdik.DDD.slnx` (modern `.slnx` format, requires VS 2022+ or .NET 10 CLI).

```powershell
# Build
dotnet build src/MartinDrozdik.DDD.slnx

# Run all tests
dotnet test src/MartinDrozdik.DDD.slnx

# Run tests for a single project
dotnet test src/MartinDrozdik.DDD.Tests/MartinDrozdik.DDD.Tests.csproj
dotnet test src/MartinDrozdik.DDD.Options.Tests/MartinDrozdik.DDD.Options.Tests.csproj
dotnet test src/MartinDrozdik.DDD.Web.Tests/MartinDrozdik.DDD.Web.Tests.csproj
dotnet test src/MartinDrozdik.DDD.Demo.Tests/MartinDrozdik.DDD.Demo.Tests.csproj

# Pack NuGet packages (auto-generated on build via GeneratePackageOnBuild)
dotnet pack src/MartinDrozdik.DDD/MartinDrozdik.DDD.csproj --configuration Release
```

## Architecture

This repo publishes four NuGet packages built on top of each other:

```
MartinDrozdik.DDD          ← core DDD primitives
MartinDrozdik.DDD.Options  ← validated configuration options (depends on core, no ASP.NET)
MartinDrozdik.DDD.Web      ← ASP.NET Core infrastructure (depends on Options)
MartinDrozdik.DDD.Testing  ← xUnit test helpers (depends on Web)
```

`MartinDrozdik.DDD.Demo` is a reference application; `MartinDrozdik.DDD.Demo.Tests` exercises it end-to-end.

### Core library (`MartinDrozdik.DDD`)

| Namespace area | What lives there |
|---|---|
| `Templates` | `ValueObject`, `TextValueObject<TSelf>` (+ `ITextValueObject<TSelf>` with its static `Rules` and `New` factory, + `CheckedText<TSelf>`, the constructor argument only the library can create), `NumberValueObject<TSelf, TNumber>` (the same shape for one number: `INumberValueObject`, `CheckedNumber`; ordered by `<`/`>`/`IComparable`, no arithmetic), `IDomainEntity<TIdentity>`, `IAggregateRoot<TIdentity>` base classes/interfaces |
| `Texts` | `TextRules`: an immutable, fluent list of normalizations and checks for a string (`Trim`, `Truncate`, `NotEmpty`, `MaxLength`, `Format`, `Must`…, each check's error shaped by `WithCode`/`WithMessage`), reused by `TextValueObject` and by larger value objects; `TextFormat` enumeration (kebab-case, snake_case, PascalCase, camelCase) |
| `Numbers` | `NumberRules<TNumber>`: the counterpart of `TextRules` for any `INumber<TNumber>` (`Clamp`, `Min`, `Max`, `Between`, `Positive`, `Must`…; `Round`/`MaxDecimals` are extensions for floating-point types and `decimal`); always refuses NaN. Both rule types run on the internal `Rules/RuleSteps<T>` |
| `Identities` | Strongly-typed ID wrappers: `GuidIdentity<T>`, `IntIdentity<T>`, `StringIdentity<T>` + EF Core converters |
| `Specifications` | `ISpecification<TContext>` returning `SpecificationResult`; composable via `And`/`Or`/`Not`/`Tautology`/`Contradiction` |
| `Errors` | `Error`, `ErrorBuilder` (fluent), `AggregateError` (its `Details` join those of its `Errors`), `Result<T>`; `Result.Combine` (2–6 results → tuple, or one error unchanged, or an `AggregateError`) |
| `Exceptions` | `BusinessRuleException`, `BusinessRuleValidationException`, `BusinessNotFoundException`, `BusinessConflictException` |
| `Enumerations` | `Enumeration` base class — object-oriented enums with behavior and properties; `ToStructEnum`/`FromStructEnum` map to and from a plain .NET `enum` for API contracts |
| `Mediator` | `ICommand<TResponse>` + `ICommandHandler`, `IQuery<TResponse>` + `IQueryHandler`; pipeline integrators: `LoggingPipelineIntegrator`, `ValidationPipelineIntegrator` |
| `Blobs` | Contracts for file storage: `Stores/` holds `IBlobStore` (bytes only) with its write options, receipt, entry and the shared `BlobContentCopier`; `BlobKey` (`{container}/{blobId}`)/`BlobContainer`, `BlobName` (a sanitized copy of the original name, kept only in the catalogue), `BlobMetadata`, `Checksums/` with `BlobChecksum` and the `ChecksumAlgorithm` enumeration, `Signatures/` with `ContentSignature` (the magic numbers `BlobContentCopier` checks before the first write), the `Blob` catalogue model, the `IBlobStorage<TContext>` façade with its request record and the `BlobUpload` of step 1, `Sweepers/` with `IBlobSweeper` and `BlobSweepResult`, and the `DeleteBlobMessage` outbox message. The implementations (EF Core mapping, `FileBlobStore`, `BlobStorage<TDbContext>`, the sweeper) live in `.Web` |

### Options library (`MartinDrozdik.DDD.Options`)

`IAppOptions` (a `static abstract string Section`) and `IValidatedAppOptions<T>` (plus a `static abstract AbstractValidator<T> Validator`), registered with `AddAppOptions<T>()` / `AddValidatedAppOptions<T>()` — strict binding (`ErrorOnUnknownConfiguration = true`) validated on start. `ConfigurationManagerExtensions` reads options during startup, before the container exists. **Deliberately has no ASP.NET Core dependency** so business and infrastructure layers can own their own options; `MartinDrozdik.DDD.Web` adds only `IWebHostBuilder.SetOption<T>()` on top.

### Web library (`MartinDrozdik.DDD.Web`)

Entry point is two extension methods: `AddAppServices()` and `UseAppMiddlewares()`. Every module (OpenTelemetry, health checks, HTTP resilience, OpenAPI, RFC 7807 error formatting, FluentValidation config validation, old-URL redirects via `AddPermanentRedirect`/`AddTemporaryRedirect` + `app.UseRedirects()`) is optional and composable.

Two stateful modules sit on top of a consumer's `DbContext` and are mapped in its `OnModelCreating`:

- **Transactional outbox** — `AddOutbox<TDbContext>(config => ...)` (or with an `Action<OutboxOptions<TDbContext>>` first) + `modelBuilder.AddOutbox(TableName)` (name required, `TableName` = name + optional schema, implicit from string). `IOutbox<TDbContext>.AddOnSave(context, message)` only tracks a row in the context the caller passes in; the caller's `SaveChangesAsync` commits it. Every operation takes that context and is committed by the caller's save; the outbox holds no context (registered as a singleton) and never opens a context or transaction of its own: `AddOnSave` has overloads with and without `OutboxMessageSettings` (e.g. `AvailableAt`) - no nullable parameters in the public API -, plus `RemoveOnSaveAsync` and `PostponeOnSaveAsync`. To undo a side effect unless a transaction commits, the caller saves an `AddOnSave()` with a later `AvailableAt` first, then takes it back with `RemoveOnSaveAsync()` in the commit that keeps the side effect. **One outbox per context**: each `AddOutbox<T>` has its own `OutboxRegistry<T>`, `OutboxOptions<T>`, `IOutboxProcessor<T>`, `OutboxDispatchRecurringTask<T>` (`AddOutboxDispatchRecurringTask<T>`, requires the outbox first), trigger, `OutboxTaskTriggerInterceptor<T>` (attached by the user, only reacts to `T`), health check (`outbox-{T}`) and table; a second call for the same context throws. A processor reads, claims and delivers only the types of its own registry (the batch query filters by the registered keys, which are lowercase-only and compare ordinally; `OutboxRegistry<T>.TryGet`; the `OutboxRegistration` carries a `Dispatch` delegate closed over the message type, which deserializes and calls the handler - no keyed services). Message types are shared through the non-generic `OutboxConfig` (`config.WithEmails()`-style extensions): the handler is registered once app-wide (one CLR type ↔ one handler, else it throws); a key is unique only within an outbox (one key ↔ one CLR type per registry). No dispatch task = produce only; a worker with the identical `AddOutbox` + the dispatch task delivers.
  - **Keep [`OutboxDiagram.md`](src/MartinDrozdik.DDD.Web/OutboxDiagram.md) in sync.** It maps the message states and the processor run. Update it in the same change whenever you touch states, transitions or the processing flow (`OutboxMessage` Claim/Mark…/Postpone, the `OutboxProcessor` batch loop, retries, leases, dead-lettering, retention, tickets, `IOutbox` operations). Keep it a short guide that points into the code, not a restatement of it. Start transition labels with a bracketed number, `(1.)`: a bare `1. ` breaks on GitHub ("Unsupported markdown: list"). Style classes by border only (`stroke-width`, `stroke-dasharray`), because fixed fills are unreadable in dark mode.
- **Blob storage** — `AddBlobs<TDbContext>(blobs => blobs.WithContainer(...))` + a store (`AddFileBlobStore(files => files.WithContainer(container, folder))`) + `modelBuilder.AddBlobs()` (or `AddBlobs(TableName)`), and **requires** the outbox of the same context with `config.WithBlobs()`, added *before* `AddBlobs` (it throws otherwise). Blob storage is added once per application (a second `AddBlobs` throws). Containers are isolated entities: each is registered explicitly with its own `BlobContainerOptions` (named options) and its own folder; an upload to an unregistered container throws. The sweep is global, configured by `BlobSweepOptions` via `WithSweep`. `IBlobStorage<TDbContext>` coordinates an `IBlobStore` (content) with the `Blob` catalogue table, and every method takes the caller's context; every removal of content is an outbox message. An upload takes two saves by the caller: `PrepareUpload()` tracks the removal of the content for after the grace period (save 1), then `AddOnSaveAsync(BlobUpload)` writes the content, tracks the row and cancels that removal (save 2), so a rollback cleans up after itself. `AddOnSaveAsync` throws when save 1 has not happened. `IBlobSweeper` only handles expiry. Every operation is idempotent — a blob that is already gone is a success, not an error.

### Testing library (`MartinDrozdik.DDD.Testing`)

- `TestedApp<TProgram>` / `TestedAppBuilder<TProgram>` — fluent wrapper around `WebApplicationFactory` for integration tests
- Free base classes for smoke tests (health check, OpenAPI, error handling)
- EF Core helpers: entity mapping, migration, connectivity, and model compilation assertions

## Writing prose

Follow the [stop-slop](.claude/stop-slop/SKILL.md) rules for all prose you write: READMEs, XML doc comments, Markdowns, commit messages and replies. Check the text against [phrases.md](.claude/stop-slop/references/phrases.md), [structures.md](.claude/stop-slop/references/structures.md) and [examples.md](.claude/stop-slop/references/examples.md) before you deliver it.

## Coding conventions

- **File-scoped namespaces** everywhere.
- **XML doc comments** must use `<see cref="X"/>` for any referenced types/members.
- Use `nameof()` for any string that refers to a method, property, or parameter name.
- **Test method naming**: sentence description in `snake_case`, e.g. `Equals_successfully_returns_true_for_equal_parameters`.
- **Test structure**: three commented sections — `// Arrange`, `// Act`, `// Assert`.
- Test classes end with the `Tests` suffix.
- Test framework: **xUnit v3** (newest version).

## Demo as reference

When looking for usage examples, check `src/MartinDrozdik.DDD.Demo/`:

- `Models/` — Aggregate, Entity, ValueObject, Enumeration examples
- `Requests/` — Command/Query handlers
- `Context/` — EF Core setup with strongly-typed ID converters
- `Program.cs` — minimal startup using `AddAppServices()` / `UseAppMiddlewares()`
