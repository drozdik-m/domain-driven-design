---
description: Use when implementing DDD building blocks with MartinDrozdik.DDD — ValueObject, a string value object with TextValueObject/TextRules (max length, format, custom error codes), a number value object with NumberValueObject/NumberRules (min, max, range, rounding), Entity, AggregateRoot, strongly-typed IDs, Enumerations, Specifications, error handling with ErrorBuilder/Result<T>, the CQRS Mediator with Commands, Queries, and Pipelines, outbox message contracts (IOutbox<TContext>, IOutboxMessage, IOutboxMessageHandler, OutboxMessageType), or printing a type name in a log, exception or validation message (GetReadableName).
---

You are an expert in the **MartinDrozdik.DDD** library. Generate correct, idiomatic code using its specific APIs and patterns.

## Request

$ARGUMENTS

If the domain model is ambiguous (unclear whether something is an Entity or Value Object, what the aggregate boundary is, etc.) ask one focused question before generating code.

---

## Rules

- **Use** naked `Guid`, `int`, or `string` for entity/aggregate IDs or typed identity wrappers depending on current project practices.
- **Never** use base classes where interfaces suffice — `IDomainEntity`, `IAggregateRoot` are marker interfaces, not base classes.
- **Never** use `Guid.NewGuid()` — use `Guid.CreateVersion7()`.
- **Prefer** a result type for expected domain failures; throw exceptions at API boundaries where middleware translates them to HTTP responses.
- **Use** FluentValidation at system boundaries (input DTOs); use Specifications for named, reusable domain rules on domain objects.
- **Never** send a command from inside another command handler — extract the shared work into a service both handlers call. See [Handlers never call handlers](#handlers-never-call-handlers).
- **Never** hand-write length, emptiness or format checks for a string in the domain — use `TextRules`, or `TextValueObject<TSelf>` when the string is a concept of its own. See [TextRules](#textrules).
- **Never** hand-write range, sign or precision checks for a number in the domain — use `NumberRules<TNumber>`, or `NumberValueObject<TSelf, TNumber>` when the number is a concept of its own. See [Number Value Object](#number-value-object).
- **Never** hand-write equality on a `ValueObject` subclass — the base already provides all of it. See [Value Object equality](#value-object-equality-is-already-implemented).
- **Always** pass `IOutbox<TContext>` the **same** context instance whose `SaveChangesAsync` saves the aggregate — `outbox.AddOnSave(context, message)`, then `context.SaveChangesAsync()`. See [Same context as the aggregate](#same-context-as-the-aggregate--always-check).
- **Use** `type.GetReadableName()` instead of `type.Name` whenever a type name ends up in a log, exception or validation message — `Name` prints ``List`1``. See [Readable type names](#readable-type-names).

Install: `dotnet add package MartinDrozdik.DDD`

---

## When to use which construct

### Value Object vs Entity

| | Value Object | Entity |
|---|---|---|
| Identity | None — defined by its attributes | Persistent ID, independent of attributes |
| Equality | By value (all attributes equal) | By ID |
| Mutability | Immutable | Mutable over its lifetime |
| Examples | `Money`, `Address`, `InvoiceNumber`, `DateRange` | `Person`, `Order`, `Product` |

**Decision test:** *"If I replace this instance with another that has identical data, does it matter?"* No → Value Object. Yes → Entity.

### Entity vs Aggregate Root

An **Entity** belongs inside an aggregate; it is only accessible through its root and cannot be loaded or saved independently.

An **Aggregate Root** is:
- The consistency boundary — enforces all invariants for the entities it contains
- The unit of persistence — one `DbSet<T>` per aggregate root
- Directly accessible from application code

**Decision test:** *"Can this concept be loaded and manipulated independently, or does it only make sense as part of something else?"* Standalone → Aggregate Root. Subordinate → Entity.

### Enumeration vs enum

Use `enum` when: purely numeric flags, no behavior, no extra properties, no string serialization.

Use `Enumeration` when any of the following apply:
- Must serialize to strings in DB or JSON
- Carries behavior (methods like `CanBeModified()`)
- Has extra display or metadata properties
- Needs to be extended without touching switch statements

It is not either/or at the boundary: keep the `Enumeration` in the domain and declare a plain `enum` for the public API contract, then map between them with `ToStructEnum` / `FromStructEnum` — see [Exposing an enumeration through an API](#exposing-an-enumeration-through-an-api).

### Specifications vs FluentValidation

**FluentValidation** — input validation at system boundaries (API request DTOs): format, type, nullability, range.

**Specifications** — business rules inside the domain layer, when:
- The rule has a meaningful reusable name (`IsDraftSpecification`)
- The rule must explain *why* it failed, not just *that* it failed
- Rules are composed from simpler rules

Never use Specifications for null checks or format validation — that is FluentValidation's job. Keep specifications focused on complex, reusable domain rules.

### Results vs Exceptions

Results live in `MartinDrozdik.DDD.Results` `Result<T, E>`, `UnitResult<E>` and `IResult<T, E>` 
are owned by `MartinDrozdik.DDD` and pair with its own `Error` type, so the shape you will
almost always want is `Result<T, Error>` / `UnitResult<Error>`.

That namespace shadows ASP.NET Core's static `Results` helper for any code nested under
`MartinDrozdik.DDD`, so ASP.NET code must call `TypedResults.Ok(...)` / `TypedResults.Problem(...)`
rather than `Results.*` — see the `ddd-web` skill.

Create them with `Result.Success<T, E>(value)`, `Result.Failure<T, E>(error)`, `UnitResult.Success<E>()`
and `UnitResult.Failure(error)`, or lean on the implicit conversions — returning a value gives a success,
returning an error gives a failure, and a `Result<T, E>` converts to a `UnitResult<E>`.
`ErrorBuilder.BuildUnitResult()` is the shortcut from a built `Error` to a failed `UnitResult<Error>`.

Both are `readonly struct`s. `Value` throws on a failure and `Error` throws on a success, so branch with
`TryGetValue` / `TryGetError`, or compose with `Map`, `MapError`, `Bind`, `Ensure`, `Tap`, `TapError` and
`Match` (each with an `Async` counterpart for `Task`-returning continuations), which short-circuit on the
first failure.

#### Combining results

`Result.Combine(first, second, ...)` takes two to six `Result<T, Error>`s, checks all of them (no short-circuit)
and returns `Result<(T1 First, T2 Second, ...), Error>`:

| Failures | Combined result |
|---|---|
| none | success with the values as a named tuple, in argument order |
| one | that error, unchanged (its own code survives) |
| several | `AggregateError`: code `ErrorCodes.InvalidObject`, message "Invariants have been violated.", `Details` = the details of every failure in order, `Errors` = the failures with their codes |

Use it when the caller must see every invalid field at once (value object factories with several parts, command
handlers creating several value objects). The front end reads one detail per field from the problem details; the
per-failure codes survive only in `AggregateError.Errors`, in process.

```csharp
var result = Result.Combine(PersonName.Create(command.Name), Email.Create(command.Email))
    .Map(parts => Person.Create(parts.First, parts.Second));
```

**`Result<T, Error>`** — when failure is an expected, valid business outcome; forces callers to handle both paths explicitly.

**Exceptions** — when the failure is truly unexpected, or at an API handler boundary where exceptions bubble to error middleware anyway.

Exception → HTTP status (via `MartinDrozdik.DDD.Web`):

| Exception | HTTP status | When to throw |
|---|---|---|
| `BusinessRuleValidationException` | 400 Bad Request | User input violated a business rule |
| `ValidationException` (FluentValidation) | 400 Bad Request | Input failed validation |
| `BusinessNotFoundException` | **404 Not Found** | A required resource does not exist |
| `BusinessConflictException` | **409 Conflict** | The request clashes with the current state, e.g. someone changed it first. EF Core's `DbUpdateConcurrencyException` gets the same answer |
| `BusinessRuleException` | 500 Internal Server Error | Unexpected business state violation |

### Mediator vs direct calls

Use the **Mediator** when commands/queries cross module boundaries or when you need pipeline behavior (logging, validation, transactions) applied uniformly.

Use direct service calls within a single, self-contained module where mediator overhead adds no value.

**Commands** mutate state. **Queries** only read. Never mix them in one handler.

### Outbox vs doing it inline

A handler that changes state **and** calls the outside world (email, webhook, another service) does two writes
with no transaction across them: crash in between and the state and the side effect disagree, forever. Enqueue an
outbox message instead — it commits with the aggregate and is delivered afterwards, with retries.

Do it inline when the work is purely inside the same transaction, or when the caller must see the result.

### Handlers never call handlers

A command handler must **never** dispatch another command (and a query handler must never dispatch
another query). Chained dispatch turns the mediator into an invisible call graph: the pipeline runs
twice, logging and validation nest, transaction boundaries blur, and the real dependency between the
two handlers is hidden behind a message type that no compiler or IDE can trace. That is the spaghetti
layer — every handler becomes a potential caller of every other handler.

When two handlers need the same work, that work is a **domain or application service**. Extract it,
inject it into both handlers, and let each handler stay a thin adapter: translate the request, call
the service, translate the outcome.

```csharp
// ❌ Command handler dispatching another command
public class RegisterCustomerCommandHandler(IMediator mediator)
    : ICommandHandler<RegisterCustomerCommand, CustomerId>
{
    public async Task<CustomerId> HandleAsync(
        RegisterCustomerCommand command, CancellationToken cancellationToken)
    {
        var customerId = await CreateCustomerAsync(command, cancellationToken);

        // Hidden coupling: pipeline runs again, transaction scope is unclear,
        // and "who creates invoices?" is no longer answerable by reading this file.
        await mediator.SendCommand<CreateInvoiceCommand, InvoiceId>(
            new CreateInvoiceCommand(customerId, command.SignUpFee), cancellationToken);

        return customerId;
    }
}
```

```csharp
// ✅ Shared logic lives in a service both handlers depend on
public interface IInvoiceIssuer
{
    Task<InvoiceId> IssueAsync(CustomerId customerId, decimal total, CancellationToken cancellationToken);
}

public class RegisterCustomerCommandHandler(IInvoiceIssuer invoiceIssuer)
    : ICommandHandler<RegisterCustomerCommand, CustomerId>
{
    public async Task<CustomerId> HandleAsync(
        RegisterCustomerCommand command, CancellationToken cancellationToken)
    {
        var customerId = await CreateCustomerAsync(command, cancellationToken);
        await invoiceIssuer.IssueAsync(customerId, command.SignUpFee, cancellationToken);
        return customerId;
    }
}

public class CreateInvoiceCommandHandler(IInvoiceIssuer invoiceIssuer)
    : ICommandHandler<CreateInvoiceCommand, InvoiceId>
{
    public Task<InvoiceId> HandleAsync(
        CreateInvoiceCommand command, CancellationToken cancellationToken)
        => invoiceIssuer.IssueAsync(command.CustomerId, command.Total, cancellationToken);
}
```

Rules of thumb:

- One request in → one handler → services and aggregates. The mediator is the entry point of a call,
  never a step inside one.
- If a handler needs data another query already returns, call the underlying repository or service
  directly rather than dispatching the query.
- If the second action is a genuine reaction to the first rather than shared logic, model it as a
  domain event handled after the fact — not as a nested command.

---

## Implementation reference

### Value Object

```csharp
public class InvoiceNumber : ValueObject
{
    private InvoiceNumber(int year, int order)
    {
        Year = year;
        Order = order;
    }

    public int Year { get; }
    public int Order { get; }

    public static InvoiceNumber Create(int year, int order)
        => new(year, order);

    protected override IEnumerable<object?> GetEqualityComponents()
    {
        yield return Year;
        yield return Order;
    }
}
```

#### Value Object equality is already implemented

**Overriding `GetEqualityComponents()` is the entire contract.** `ValueObject` derives everything else from
it, so a subclass gets working value equality for free and must not add any of it by hand:

| Member | Where it comes from | Do you write it? |
|---|---|---|
| `operator ==` / `operator !=` | declared on `ValueObject`, null-safe | **No** — redeclaring on a subclass hides the base operators |
| `Equals(object?)` | overridden on `ValueObject` | **No** |
| `GetHashCode()` | overridden on `ValueObject`, folds each component with `HashCode.Combine` | **No** |
| `Equals(ValueObject?, ValueObject?)`, `GetHashCode(ValueObject)` | `ValueObject : IEqualityComparer<ValueObject>` | **No** |

Behaviour worth knowing, so you never have to go read the base class:

- Components are compared with `SequenceEqual`, so **order matters** — always `yield return` in a stable order.
- A `null` component is legal and hashes as `0`.
- `ValueObject` implements `IEqualityComparer<ValueObject>` and `IEqualityOperators<ValueObject, ValueObject, bool>`.
  It does **not** implement `IEquatable<T>`, and a subclass does not get `IEqualityOperators<TSelf, TSelf, bool>`.
  This matters when picking an `EqualityAssert` overload in tests — see the `ddd-testing` skill.
- There is **no runtime type check**: two different `ValueObject` subclasses whose components happen to match
  compare equal. Add a discriminator component if that is a real risk for your type.

Everything that derives from `ValueObject` inherits this: `Identity<TSelf, TKey>` (and so every strongly-typed
ID), `Enumeration`, `Error`, and `ErrorCode`.

#### Text Value Object

A value object that wraps one string (a name, a description, a slug) derives from `TextValueObject<TSelf>`. Do
not hand-write the constructor checks, `Create`, `ToString` or equality for it:

```csharp
public sealed class ProjectDescription(CheckedText<ProjectDescription> text)
    : TextValueObject<ProjectDescription>(text), ITextValueObject<ProjectDescription>
{
    public const int MaxLength = 2000;

    public static TextRules Rules { get; } = TextRules.For(nameof(Project.Description))
        .Trim()
        .NotEmpty()
        .MaxLength(MaxLength).WithCode(ProjectErrorCodes.DescriptionTooLong).WithMessage($"A description may be at most {MaxLength} characters long.");

    static ProjectDescription ITextValueObject<ProjectDescription>.New(CheckedText<ProjectDescription> text) => new(text);
}
```

- `Create(string?)` returns `Result<TSelf, Error>`; `CreateOrThrow(string?)` throws `BusinessRuleValidationException`.
  Both apply the rules once, and `Value` holds the normalized text.
- The constructor takes a `CheckedText<TSelf>`, never a `string`. Only `Create`, `CreateOrThrow` and `Empty` make
  one (its constructor is `internal`), so a public primary constructor is safe: no code outside the library can
  pass it an unchecked text. `default(CheckedText<TSelf>)` holds no text and the base constructor throws
  `ArgumentException` for it. A private constructor works too: `private X(CheckedText<X> text) : base(text) { }`.
- Implement `ITextValueObject<TSelf>.New` **explicitly** as `=> new(text)`. It is how the base class calls the
  constructor (no reflection); leaving it out is a compile error. Never call `New` yourself; use `Create`.
- `TSelf.Empty` is a cached placeholder holding `string.Empty`, built **without** the rules. Use it only to give a
  non-nullable property a default before a real value exists (EF Core's parameterless constructor, object
  initializers), as `public PersonName Name { get; private set; } = PersonName.Empty;`. It may break the rules
  (`NotEmpty`), so never save or return it as a real value; replace it in the factory. It equals a valid empty
  instance of the same type.
- `Rules` must be a `{ get; } =` property (built once), not `=>`. What the rules can do is in [TextRules](#textrules).
- Two text value objects of different types holding the same text are **not** equal (the type is an equality
  component), unlike plain `ValueObject` subclasses.
- Keep the limit in a `const` and use it for `HasMaxLength` in the EF mapping too.

#### TextRules

`TextRules` (namespace `MartinDrozdik.DDD.Texts`) is an immutable, fluent list of steps for one string: normalizations
that change it and checks that refuse it. `TextValueObject` reads it from `Rules`, but it works on its own in any
value object, entity or aggregate method that takes a string.

```csharp
using MartinDrozdik.DDD.Texts;

TextRules rules = TextRules.For(nameof(Project.Code))       // the key of the error detail
    .Trim()                                                  // normalization
    .ToLowerInvariant()                                      // normalization
    .NotEmpty()                                              // check, default error
    .MaxLength(20).WithCode("ProjectCodeTooLong")            // check, own code, default message
    .Format(TextFormat.KebabCase).WithMessage(v => $"'{v}' is not a valid project code.");

Result<string, Error> result = rules.Apply(input);          // normalized text or the first error
string code = rules.ApplyOrThrow(input);                     // throws BusinessRuleValidationException
```

| Method | Kind | Effect | Default message |
|---|---|---|---|
| `For(property)` | start | New empty rules; `property` keys the error detail | |
| `WithProperty(property)` | copy | Same steps, reported under another key | |
| `Trim()` | normalization | Removes leading and trailing white space | |
| `ToLowerInvariant()` / `ToUpperInvariant()` | normalization | Changes the case, invariant culture | |
| `Truncate(n)` | normalization | Cuts a text longer than `n` chars instead of refusing it, using `string.Truncate`, so it never splits a character (the result may be a little shorter); `n` must be positive | |
| `Normalize(Func<string, string>)` | normalization | Custom change; returning `null` throws `InvalidOperationException` | |
| `NotEmpty()` | check | Refuses `null`, empty and white space | `'P' must not be empty.` |
| `MinLength(n)` / `MaxLength(n)` | check | Refuses fewer / more than `n` chars (`string.Length`, same unit as `nvarchar(n)`); `n` must be positive | `'P' must be at most n characters long, but it is m.` |
| `Format(TextFormat)` | check | Refuses text in another format | `'P' must be written in kebab-case, such as 'invoice-scans'.` |
| `Matches(Regex)` | check | Refuses text the regex does not match; anchor it with `^` and `\z` yourself | `'P' is not in the expected format.` |
| `Must(Func<string, bool>, message)` | check | Refuses text the predicate rejects | the given message |
| `WithCode(ErrorCode)` | error | Code of the check right before it | |
| `WithMessage(string)` / `WithMessage(Func<string, string>)` | error | Message of the check right before it; the func gets the normalized text | |
| `Apply(string?)` | run | `Result<string, Error>`: the normalized text or the first error | |
| `ApplyOrThrow(string?)` | run | The normalized text, or throws the error as `BusinessRuleValidationException` | |

`TextFormat` is a `StaticEnumeration` with `KebabCase` (`invoice-scans`), `SnakeCase` (`invoice_scans`),
`PascalCase` (`InvoiceScans`) and `CamelCase` (`invoiceScans`). All accept ASCII letters and digits only. For any
other shape use `Matches` or `Must`.

How the rules behave:

- **Order matters.** Steps run in the order they are added. A check sees the text as the normalizations before it
  left it: `.Trim().MaxLength(3)` accepts `" abc "`, `.MaxLength(3).Trim()` refuses it.
- **Fail fast.** The first failed check stops the rest, so the error has exactly one detail. Put `NotEmpty()` before
  `Format()` so an empty text gets the empty message.
- **Cut or refuse.** `MaxLength(n)` refuses a long text: use it for input the user must fix (a name, a code).
  `Truncate(n)` cuts it: use it for text you only store (a title from an import, a user agent, a note). Put it after
  `Trim()`.
- **`null` counts as empty.** Without `NotEmpty()` or `MinLength()`, `Apply(null)` succeeds with `""`.
- **The error shape** equals this, so the front end gets the code and the field:

  ```csharp
  new ErrorBuilder()
      .WithCode(code)                 // WithCode(...), else ErrorCodes.InvalidObject
      .WithMessage(message)           // WithMessage(...), else the default message
      .WithDetail(property, message)  // property from For(...) / WithProperty(...)
      .Build();
  ```

- **`WithCode` / `WithMessage` change only the check right before them.** Called on empty rules or right after a
  normalization, they throw `InvalidOperationException`. Give each check its own code when the front end must tell
  them apart.
- **Immutable.** Every method returns a new instance, so extending shared rules never changes them. Keep shared
  rules in a `static readonly` field and build them once, not per call.
- Messages never contain the refused text by default, since it can be personal data. Add it with
  `WithMessage(v => ...)` only when that is safe.

Reuse the rules for the text parts of a larger value object. Check every part with `Apply` and join the results with
`Result.Combine`, so the caller gets every invalid field in one error (see [Combining results](#combining-results)).
Do not chain `ApplyOrThrow` per part: it throws on the first part and hides the rest.

```csharp
public sealed class Address : ValueObject
{
    private static readonly TextRules Line = TextRules.For("Line").Trim().NotEmpty().MaxLength(100);
    private static readonly TextRules StreetRules = Line.WithProperty(nameof(Street));
    private static readonly TextRules CityRules = Line.WithProperty(nameof(City));

    private Address(string street, string city)
    {
        Street = street;
        City = city;
    }

    public string Street { get; }
    public string City { get; }

    public static Result<Address, Error> Create(string? street, string? city)
        => Result.Combine(StreetRules.Apply(street), CityRules.Apply(city))
            .Map(parts => new Address(parts.First, parts.Second));

    protected override IEnumerable<object?> GetEqualityComponents()
    {
        yield return Street;
        yield return City;
    }
}
```

#### Number Value Object

A value object that wraps one number (a price, a quantity, a percentage) derives from
`NumberValueObject<TSelf, TNumber>`, where `TNumber` is any struct implementing `INumber<TNumber>` (`int`, `long`,
`decimal`, `double`…). It has the same shape as [TextValueObject](#text-value-object):

```csharp
using MartinDrozdik.DDD.Numbers;

public sealed class Price(CheckedNumber<Price, decimal> number)
    : NumberValueObject<Price, decimal>(number), INumberValueObject<Price, decimal>
{
    public static NumberRules<decimal> Rules { get; } = NumberRules<decimal>.For(nameof(Product.Price))
        .Round(2, MidpointRounding.AwayFromZero)
        .Positive()
        .Max(1_000_000).WithCode(ProductErrorCodes.PriceTooHigh);

    static Price INumberValueObject<Price, decimal>.New(CheckedNumber<Price, decimal> number) => new(number);
}
```

`Create`, `CreateOrThrow`, the `CheckedNumber` constructor argument, the explicit `New` and the `{ get; } =` rules
work as they do for text. The differences:

- `Create` takes a `TNumber`, not a `TNumber?`. The caller decides what a missing number means.
- `TSelf.Empty` holds **zero**, built without the rules. It equals a real zero of the same type, so never use it to
  detect a missing value.
- Instances of the same type are ordered: `<`, `<=`, `>`, `>=`, `CompareTo`, `Order()`. A `null` is lower than any
  instance. Ordering two different types does not compile.
- There is no arithmetic, because the result may break the rules: `Price.Create(a.Value + b.Value)`.
- `ToString()` uses the invariant culture. Format `Value` for text shown to a user.

`NumberRules<TNumber>` works on its own too, and shares `WithProperty`, `WithCode`, `WithMessage`, `Apply`,
`ApplyOrThrow`, the ordering of steps, the fail-fast behaviour and the error shape with [TextRules](#textrules):

| Method | Kind | Effect | Default message |
|---|---|---|---|
| `Clamp(min, max)` | normalization | Moves a number outside the range to its nearest end | |
| `Round(n, MidpointRounding)` | normalization | Rounds to `n` decimal places; only for `IFloatingPoint` types (`decimal`, `double`, `float`…) | |
| `Normalize(Func<TNumber, TNumber>)` | normalization | Custom change | |
| `Min(n)` / `Max(n)` | check | Refuses lower / higher numbers; `n` passes | `'P' must be at least n.` |
| `Between(min, max)` | check | Refuses numbers outside the range; both ends pass | `'P' must be between min and max.` |
| `GreaterThan(n)` / `LessThan(n)` | check | Like `Min` / `Max`, but `n` fails too | `'P' must be greater than n.` |
| `Positive()` | check | Refuses zero and negative numbers | `'P' must be greater than 0.` |
| `NotNegative()` | check | Refuses negative numbers | `'P' must not be negative.` |
| `NotZero()` | check | Refuses zero | `'P' must not be zero.` |
| `MaxDecimals(n)` | check | Refuses more than `n` decimal places, ignoring trailing zeros; `IFloatingPoint` types only, prefer `decimal` | `'P' must have at most n decimal places.` |
| `Must(Func<TNumber, bool>, message)` | check | Refuses a number the predicate rejects | the given message |

NaN fails with `'P' must be a number.` even without any checks. An infinity passes unless a limit refuses it. A NaN
limit, `min > max` or more decimal places than the type can round to throw while the rules are built.

Pick the right tool:

| You need | Use |
|---|---|
| A string that is a domain concept of its own (name, code, description) | `TextValueObject<TSelf>` with `Rules` |
| A string part of a larger value object, or a plain `string` property guarded in an aggregate method | `TextRules` + `Apply` / `ApplyOrThrow` |
| A number that is a domain concept of its own (price, quantity, percentage) | `NumberValueObject<TSelf, TNumber>` with `Rules` |
| A number part of a larger value object, or a plain number property guarded in an aggregate method | `NumberRules<TNumber>` + `Apply` / `ApplyOrThrow` |
| Rules across several properties of an input DTO at the system boundary | FluentValidation |
| A named, reusable rule over a whole domain object | Specification |

### Entity

```csharp
public class Person : IDomainEntity<PersonId>
{
    private Person(PersonId id, string fullName)
    {
        Id = id;
        FullName = fullName;
    }

    public PersonId Id { get; }
    public string FullName { get; }

    public static Person Create(string fullName)
        => new(new PersonId(Guid.CreateVersion7()), fullName);
}
```

### Aggregate Root

Same shape as Entity — only the interface changes:

```csharp
public class Invoice : IAggregateRoot<InvoiceId> { ... }
```

Both markers are detectable at runtime, which is how infrastructure code applies conventions per role
(`MartinDrozdik.DDD.Templates.TypeExtensions`):

```csharp
typeof(Invoice).IsAggregateRoot();  // true
typeof(Person).IsDomainEntity();    // true
```

### Strongly-Typed Identities

```csharp
public class PersonId(Guid key)   : GuidIdentity<PersonId>(key);
public class OrderId(int key)     : IntIdentity<OrderId>(key);
public class SkuId(string key)    : StringIdentity<SkuId>(key);
```

EF Core mapping. The library ships `IdentityConverter<TIdentity, TKey>` plus the
`IdentityConverter.CreateGuid<T>(fromKey)`, `CreateInt<T>(fromKey)` and `CreateString<T>(fromKey)` factories:

```csharp
builder.Property(e => e.Id)
    .HasIdentityConvertor(IdentityConverter.CreateGuid(key => new InvoiceId(key)));

builder.Property(e => e.OrderId)
    .HasIdentityConvertor(IdentityConverter.CreateInt(key => new OrderId(key)));
```

> `HasIdentityConvertor` is **not** library API — it is a small `PropertyBuilder<T>` extension each app writes
> once. Copy it from the demo (`src/MartinDrozdik.DDD.Demo/Context/EntityFrameworkExtensions.cs`) before use.

For any other key type, such as `long`, construct the converter with both expressions:

```csharp
public class TicketId(long key) : Identity<TicketId, long>(key);

new IdentityConverter<TicketId, long>(id => id.Key, key => new TicketId(key));
```

### Enumeration

Pick the base by what the type needs to do:

| Base | Gives you | Use when |
|---|---|---|
| `Enumeration` | `Name`, value equality, implicit `string` conversion | A closed set you only reference by static member |
| `StaticEnumeration<TSelf>` | `+ FromName`, `FromNameOptional`, `GetAll()`, `FromStructEnum`, `FromStructEnumOptional` | You deserialize from a string or a .NET enum, or enumerate all members |
| `InitializableEnumeration<TSelf>` | same lookups, but the member set is supplied at startup via `Initialize(values)` | Members come from config or the database |

Each capability is declared by its own interface, so generic code can require exactly what it needs:
`IEnumerationDeserializer<TSelf>` (`FromName` / `FromNameOptional`), `IEnumerationEnumerator<TSelf>` (`GetAll`)
and `IStructEnumDeserializer<TSelf>` (`FromStructEnum` / `FromStructEnumOptional`). Both bases implement all three.

```csharp
public class InvoiceState(EnumerationName name) : Enumeration(name)
{
    public static InvoiceState Draft  => new(new EnumerationName("Draft"));
    public static InvoiceState Issued => new(new EnumerationName("Issued"));
    public static InvoiceState Paid   => new(new EnumerationName("Paid"));

    public bool CanBeModified() => this == Draft;
}
```

#### Enumeration equality is already implemented

`Enumeration : ValueObject`, so **every enumeration gets value equality for free** and must never declare its own
`==`, `Equals`, or `GetHashCode`. See [Value Object equality](#value-object-equality-is-already-implemented) for
the full contract; the enumeration-specific part is what goes into it:

**`GetEqualityComponents()` yields `Name` and nothing else.** Three consequences, all verified:

- **Reference identity is irrelevant.** `this == Draft` in `CanBeModified` works even though the property returns a
  fresh instance on every call. Members do not need to be singletons.
- **Only the name is compared.** Two instances with the same `Name` are equal even when their other properties
  differ, so a display label or metadata property is invisible to equality. That is usually what you want — but do
  not use equality to detect that two members carry different payloads.
- **There is no type check, and comparing two unrelated enumeration types is not a compile error.**
  `InvoiceState.Draft == OrderState.Draft` compiles and returns `true`, because the base `==` takes
  `(ValueObject?, ValueObject?)` and both sides yield the name `"Draft"`. Nothing warns you. Keep member names
  distinct across enumerations that meet in the same code, or compare a strongly-typed property instead.

`EnumerationName` is a `readonly struct` with its own `IEquatable<EnumerationName>` and `==`, and it compares
**case-sensitively** on `Key` — `"Draft"` and `"draft"` are different members. (It also exposes `KeyLowercase`,
but equality does not use it.)

Because an enumeration is a `ValueObject`, it does **not** implement `IEquatable<TSelf>`, which decides the
`EqualityAssert` overload you can use in tests — see the `ddd-testing` skill.

`StaticEnumeration<TSelf>` discovers its members by reflecting over the **public static fields** declared on
`TSelf`, so declare them as fields, not properties:

```csharp
public class InvoiceState(EnumerationName name) : StaticEnumeration<InvoiceState>(name)
{
    public static readonly InvoiceState Draft = new("Draft");
    public static readonly InvoiceState Issued = new("Issued");
    public static readonly InvoiceState Paid = new("Paid");
}

// IResult<InvoiceState, Error> — fails with EnumerationErrors.EnumerationNameNotFound
var state = InvoiceState.FromName("Draft");
var all = InvoiceState.GetAll();
```

EF Core mapping for an enumeration is a plain `HasConversion` over `Name.Key`:

```csharp
builder.Property(i => i.State)
    .HasConversion(e => e.Name.Key, e => new InvoiceState(e));
```

#### Exposing an enumeration through an API

An `Enumeration` is a domain type and should not appear on the public API surface. Declare a plain `enum` for
the contract and map between the two — do **not** hand-write a mapping method:

```csharp
using MartinDrozdik.DDD.Enumerations.Attributes;   // only for [EnumerationName]

public enum InvoiceStateDto
{
    Draft,
    Issued,

    // only when the names must differ
    [EnumerationName("Paid")]
    Settled,
}

// domain -> API
State = invoice.State.ToStructEnum<InvoiceStateDto>(),

// API -> domain (mirrors FromName)
var state = InvoiceState.FromStructEnum(dto.State);
```

Rules that matter:

- Matching is **by name, case-sensitively** — `EnumerationName.Key` against the .NET enum member name, unless
  `[EnumerationName]` overrides it. The attribute lives in `MartinDrozdik.DDD.Enumerations.Attributes`, so it needs
  its own `using` — the shorthand shares a name with the `EnumerationName` struct and will not resolve without it.
- `ToStructEnumOptional` and `FromStructEnumOptional` are the `null`-in/`null`-out siblings of each direction.
- A member with no counterpart **throws `BusinessRuleException`**, unlike `FromName` which returns a failed
  `IResult`. A broken mapping contract is a bug, not a business failure. Rule it out up front with
  `EnumerationStructMapping.ThrowIfIncomplete<InvoiceState, InvoiceStateDto>()` — it fails when either side has a
  member the other lacks, and belongs at startup or in a test. An `InitializableEnumeration<TSelf>` must be
  initialized before the call, because the check lists its members. In an xUnit project, derive from
  `EnumerationStructMappingTests<InvoiceState, InvoiceStateDto>` (`MartinDrozdik.DDD.Testing`) instead — a one-line
  class declaration with an empty body covers the bijection *and* both round trips.
- `FromStructEnum` goes through `FromName`, so the domain side must be a
  `StaticEnumeration<TSelf>` or an `InitializableEnumeration<TSelf>` — a plain `Enumeration` has no lookup. Generic
  code can require the capability with `where T : Enumeration, IStructEnumDeserializer<T>`.
- `[Flags]` enums and value aliases (`A = 1, B = 1`) are rejected with `ArgumentException`: a flag combination has
  no single name, and an alias makes the mapping ambiguous.

For values arriving off the wire, model binding produces undefined members (`?state=99` → `(InvoiceStateDto)99`).
Those map to nothing, so turn them into a validation failure rather than a 500:

```csharp
RuleFor(x => x.State).MustMapToEnumeration(EnumerationMap.To<InvoiceState>());
```

`EnumerationMap.To<T>()` exists only so every generic argument can be inferred — C# infers all or nothing, and
without it the call site would have to spell out the validated type, the .NET enum and the enumeration.

### Specifications

```csharp
private class IsDraftSpecification : ISpecification<Invoice>
{
    public SpecificationResult IsSatisfiedBy(Invoice invoice)
    {
        if (invoice.State != InvoiceState.Draft)
            return new ErrorBuilder()
                .WithCode("InvoiceMustBeDraft")
                .WithMessage($"Invoice must be in {InvoiceState.Draft} state.")
                .Build();

        return SpecificationResult.Satisfied;
    }
}
```

`SpecificationResult` implicitly converts to `bool`. Three evaluation paths:

```csharp
// 1. Boolean only
if (!spec.IsSatisfiedBy(context)) return;

// 2. Rich errors
var result = spec.IsSatisfiedBy(context);
if (!result) return result.Errors; // IReadOnlyList<Error>

// 3. Throw on failure
if (!spec.TrySatisfyBy(this, out var specResult))
    throw new ErrorBuilder()
        .WithCode("CannotChangeIssuer")
        .WithMessage("The issuer cannot be changed.")
        .WithSpecificationResult(specResult)
        .BuildValidationException();
```

Composition:

```csharp
var spec = new OrderTotalGreaterThan(100)
    .And(new CustomerIsVip())
    .Or(new CustomerActiveYears(5));

// & / |  — greedy: collect errors from both sides
// && / || — short-circuit when outcome is deterministic
```

```csharp
// Negation with a custom error
var notVip = new CustomerIsVip().Not(new ErrorBuilder()
    .WithCode("CustomerIsVip")
    .WithMessage("VIP customers are not eligible.")
    .Build());

// Always-true / always-false guards
var permissive = TautologySpecification<OrderContext>.Instance;
var disabled   = new ContradictionSpecification<OrderContext>(someError);
```

### Error Handling

```csharp
var error = new ErrorBuilder()
    .WithCode("InvalidInvoiceNumber")
    .WithMessage("Invoice number must be after year 2000")
    .WithDetail("Year", year.ToString())
    .Build();

throw error.ToBusinessRuleException();
```

Each piece of information is its own detail; never glue a code and a message into one value with `:` or similar.
The code travels on its own: `ToBusinessRuleException()`, `ToValidationException()` and the `Build…Exception()`
shortcuts copy `Error.Code` to `BusinessRuleException.Code`, so callers read `exception.Code` instead of parsing
details, and the web handlers send it as the `code` member of the problem details.

`GetError()` / `TryGetError()` / `GetException()` (FluentValidation failures) produce code `InvalidObject` and one
detail per failure: `(PropertyName, ErrorMessage)`, so `exception.DetailsDictionary` maps each property to its messages,
the shape of the `errors` member of validation problem details. The failure's `ErrorCode` is left out. So is the
attempted value, since it can be personal data.

`ErrorBuilder` also collapses child errors into details, and can terminate straight into a failed result
instead of an exception:

```csharp
var error = new ErrorBuilder()
    .WithCode("InvoiceInvalid")
    .WithMessage("Invoice could not be issued.")
    .WithSubErrors(lineErrors)   // flattens each sub-error's code, message and details
    .WithCause(innerException)
    .Build();

// UnitResult<Error> failure, no exception thrown
return new ErrorBuilder()
    .WithCode("InvoiceInvalid")
    .WithMessage("Invoice could not be issued.")
    .BuildUnitResult();
```

`Build()` throws if either the code or the message is missing — both are required.

`BusinessNotFoundException` is a subclass of `BusinessRuleException`; throw it when a lookup yields nothing — the web middleware maps it to **404**:

```csharp
var invoice = await repository.FindAsync(id)
    ?? throw new BusinessNotFoundException($"Invoice {id} not found.");
```

`ErrorCodes.NotFound` and `ErrorCodes.Conflict` errors become `BusinessNotFoundException` and `BusinessConflictException` in `ToBusinessRuleException()`.

`BusinessConflictException` (**409**) is for a request that clashes with the current state, such as a save based on
an old version. Build one under your own code, so the client can tell your conflicts apart, with
`BuildConflictException()` (or `error.ToConflictException()`, which keeps any code):

```csharp
if (expectedVersion != Version)
{
    throw new ErrorBuilder()
        .WithCode("InvoiceChanged")
        .WithMessage("Someone changed the invoice since it was loaded.")
        .BuildConflictException();
}

// Keep your code when EF Core finds the conflict on save; uncaught, it answers 409 under the generic Conflict code
try
{
    await context.SaveChangesAsync(cancellationToken);
}
catch (DbUpdateConcurrencyException exception)
{
    throw new ErrorBuilder()
        .WithCode("InvoiceChanged")
        .WithMessage("Someone changed the invoice since it was loaded.")
        .WithCause(exception)
        .BuildConflictException();
}
```

FluentValidation integration:

```csharp
if (new YourValidator().Validate(obj).TryGetError(out var error))
    return error;

new YourValidator().ValidateAndThrowBusiness(obj);
```

### Readable type names

`GetReadableName()` (`MartinDrozdik.DDD.Extensions`) is `Type.Name` with the generic arguments spelled out instead of
the arity suffix, and nested types prefixed with their declaring types. Use it for every type name a person reads —
log, exception and validation messages — and never `Type.Name`, which prints ``List`1`` or a bare `Request`:

```csharp
using MartinDrozdik.DDD.Extensions;

typeof(Dictionary<string, List<int>>).GetReadableName();       // Dictionary<String, List<Int32>>
typeof(List<int>[]).GetReadableName();                         // List<Int32>[]
typeof(List<>).GetReadableName();                              // List<T>
typeof(CreateInvoiceDraftCommand.Request).GetReadableName();   // CreateInvoiceDraftCommand.Request

throw new InvalidOperationException($"No handler is registered for {typeof(TRequest).GetReadableName()}.");
logger.LogInformation("Processing {RequestType}", typeof(TRequest).GetReadableName());
```

Behaviour worth knowing:

- **CLR names, no namespaces** — `Int32`, `String`, `Nullable<Int32>` (not `int?`), `ValueTuple<Int32, String>`.
- **Only the common cases are spelled out** — classes, structs, interfaces, delegates, generics, arrays and nested
  types. Pointers, by-refs and generic parameters keep `Type.Name` (`Int32*`, ``List`1&``, `T`), and so does any type
  the formatting fails on, such as a modified or signature type. Function pointers get `ToString()`, because their
  `Name` is empty. A `null` type throws `ArgumentNullException`.
- **Display only, never an identifier.** The name is not unique — two `Invoice` types in different namespaces read the
  same. Persisted keys, cache keys, log categories and outbox `MessageType`s use `FullName` or an explicit key.
- It is not the `TypeExtensions` in `MartinDrozdik.DDD.Templates` (`IsAggregateRoot` / `IsDomainEntity`) — two
  classes with the same name, so the `using` decides which one you get.

### Mediator (CQRS)

A handler is a thin adapter over services and aggregates — it never dispatches another command or
query through the mediator. See [Handlers never call handlers](#handlers-never-call-handlers).

```csharp
public record CreateInvoiceCommand(string CustomerName, decimal Total) : ICommand<InvoiceId>;
public record GetInvoiceQuery(InvoiceId Id) : IQuery<Invoice>;
```

```csharp
public class CreateInvoiceCommandHandler : ICommandHandler<CreateInvoiceCommand, InvoiceId>
{
    public async Task<InvoiceId> HandleAsync(
        CreateInvoiceCommand command, CancellationToken cancellationToken)
    {
        // ...
    }
}
```

Registration. Note `LoggingPipelineIntegrator` ships in **MartinDrozdik.DDD.Web**, not core —
`ValidationPipelineIntegrator` is the only integrator in this package:

```csharp
builder.Services.AddMediator(config =>
{
    var pipeline = new LoggingPipelineIntegrator()   // MartinDrozdik.DDD.Web
        .Merge<ValidationPipelineIntegrator>();

    config.WithCommand<CreateInvoiceCommand, InvoiceId, CreateInvoiceCommandHandler>(pipeline);
    config.WithQuery<GetInvoiceQuery, Invoice, GetInvoiceQueryHandler>(pipeline);
});

// Dispatch
var invoiceId = await mediator.SendCommand<CreateInvoiceCommand, InvoiceId>(
    new CreateInvoiceCommand(customerName, total), cancellationToken);

var invoice = await mediator.SendQuery<GetInvoiceQuery, Invoice>(
    new GetInvoiceQuery(id), cancellationToken);
```

### Outbox Messages

Contracts only — `IOutbox<TContext>`, `IOutboxMessage`, `IOutboxMessageHandler<T>`, `OutboxMessageType` and
`OutboxException` live in core (`MartinDrozdik.DDD.Outbox`) so a command handler can enqueue a side effect
without referencing ASP.NET Core. The storage, engine, retries and schedule are in **MartinDrozdik.DDD.Web** —
see the `ddd-web` skill for wiring.

Use it when a handler both changes state and causes something outside the database: the message commits in the
same transaction as the aggregate, and is delivered afterwards, at least once.

```csharp
// A plain serializable record — every member must round-trip through System.Text.Json
public sealed record InvoiceDraftedMessage(Guid InvoiceId, string InvoiceNumber, string Recipient) : IOutboxMessage
{
    public static OutboxMessageType MessageType => "invoice.drafted.v1";
}

// Throwing means "retry" — no try/catch, no bookkeeping
public class InvoiceDraftedMessageHandler(IEmailSender sender) : IOutboxMessageHandler<InvoiceDraftedMessage>
{
    public Task HandleAsync(InvoiceDraftedMessage message, CancellationToken cancellationToken)
        => sender.SendAsync(message.Recipient, $"Invoice {message.InvoiceNumber} is ready.", cancellationToken);
}
```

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

`AddOnSave()` only tracks the row — **it never saves**. Never add a `SaveChangesAsync` just to flush a message.

#### Same context as the aggregate — always check

`AddOnSave(context, message)` tracks the message in the change tracker of the context you pass in. It is only committed
together with the aggregate if the **one** `SaveChangesAsync` that saves the aggregate is called on that very instance.
Otherwise the aggregate commits and the message never does (or the other way round) — silently.

Before finishing any handler that enqueues, check:

- **Same type** — the `TContext` of `IOutbox<TContext>` is the context the aggregate is loaded from and saved by.
  `IOutbox<InvoiceDbContext>` next to `InvoiceDbContext`, never next to another context.
- **Same instance** — pass the context you save. A context from `IDbContextFactory`, a pool or a tenant's database
  works as long as that same instance is passed to the outbox and saved. The type system cannot catch a second
  instance of the right type.
- **One save** — the context that saves the aggregate is the context that saves the message; no second
  `SaveChangesAsync` on another context "for the message".
- **Other outbox users follow the same rule** — anything else that enqueues through the outbox on your behalf
  (e.g. blob storage) must be registered over the same context, `AddOutbox<InvoiceDbContext>` and
  `AddBlobs<InvoiceDbContext>`, and is passed the same context instance: `blobStorage.PrepareUpload(context, request)`.

```csharp
// Do — one context, one save
outbox.AddOnSave(context, message);
await context.SaveChangesAsync(ct);

// Do — a context from a factory works the same way
await using var context = await factory.CreateDbContextAsync(ct);
outbox.AddOnSave(context, message);
await context.SaveChangesAsync(ct);

// Don't — same type, different instance: the message is tracked in a context nobody saves
outbox.AddOnSave(otherContext, message);
await context.SaveChangesAsync(ct);
```

**The message is not the aggregate.** It is serialized now and handled minutes later, possibly on another machine,
long after the aggregate has moved on. Carry what the handler needs, not an entity graph, and make the handler
idempotent — delivery is at-least-once.

#### Versioning: end the key with `.v1`

`MessageType` is the storage key written to every row and how the outbox finds the type and handler of a row. **Renaming it
strands every stored row**, so never derive it from a type name and never rename it — bump it.

```csharp
public static OutboxMessageType MessageType => "invoice.drafted.v1";   // shipped

// Breaking change (Recipient is now required) → new type under the next key,
// registered alongside v1 until the old rows have drained
public sealed record InvoiceDraftedV2Message(Guid InvoiceId, string InvoiceNumber, string Recipient) : IOutboxMessage
{
    public static OutboxMessageType MessageType => "invoice.drafted.v2";
}
```

An added optional member keeps the key. Anything a stored v1 payload cannot satisfy bumps it. **Write `.v1` on the
first version** — a key with no version segment has nowhere to go.

## Reference

[Demo project](https://github.com/drozdik-m/domain-driven-design/tree/main/src/MartinDrozdik.DDD.Demo) — Models/, Requests/, Context/ for full working examples.
