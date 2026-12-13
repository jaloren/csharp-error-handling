# Error-handling philosophy

This is what error handling in this repository is for and how to judge a design against it. The
[patterns](error-handling-patterns.md) and the [unions reference](unions.md) apply it; where they
conflict with this page, this page wins. That includes arguing against unions where they serve these
beliefs worse than something else.

## 1. What we believe

1. **Throw what you can't handle, and handle what you can.** Throwing is right for bugs,
   process-fatal conditions and cancellation. The rule goes wrong when it is abused: handling an
   error makes code look ugly, so people call errors they could handle unhandleable and throw them,
   and the result is clean-looking business logic that pretends failure does not happen. Code that
   looks busy because it deals with its errors is honest; code that looks pristine because it throws
   them past every caller is not.
2. **Handle an error as close to where it happens as possible.** Sometimes it has to travel up, and
   then it travels as a value, in the primary control flow. Nothing leaves that flow by jumping.
3. **Let the type system make failure impossible to overlook.** An operation should show its caller
   every way it can fail, at the moment of the call, and not let the caller carry on as if it
   succeeded without deciding what happens when it doesn't. Prefer designs that force that decision
   over designs that let a caller pretend failure away.
4. **Keep the system running.** When an operation fails, whether from bad input, a broken dependency
   or a bug in our own code, report it and keep doing everything that still works: one broken
   request should not take down the rest. Shut down only when stopping is how the failure gets
   reported, as with a command-line tool that exits with an error code. Since the system keeps
   running after a failure, a failed operation must not leave shared data half-changed; there is no
   restart to wipe it clean.
5. **Work with C# as it is.** The language has holes: a caller can ignore a returned union, or take
   the success case with `is` and never look at the rest. Those are accepted as the nature of the
   platform, like Go's ignorable `err`, rather than fought with heavy tooling.

## 2. Judgment over rules

Context decides most questions, so the patterns give examples and reasons rather than mandates.

1. **What a layer does with an error depends on the domain:** recover, translate it into the
   layer's own terms, pass it up, or a mix of these. No single rule fits every layer.
2. **Ignoring a failure is fine when it is a decision.** When only success matters, use it if it is
   there and do nothing otherwise:

   ```csharp
   if (await cache.Lookup(id, ct) is User user)
   {
       Warm(user);
   }
   ```

   A discard arm (`_ =>`) is the same decision in a switch: that any case not listed, including ones
   added later, needs no handling here. Make it only where that is true.
3. **Granularity is chosen per context.** A single coarse `Failure` is fine where callers do not
   tell failures apart. Fine-grained failure types must always be possible, because switching on a
   type, with the compiler checking every case, is how code knows which situation it is in and
   handles each one differently.
4. **A widening switch is a mapping, not a dodge.** It carries the same data into the caller's
   union; passing a group of failures up in one arm is still an explicit, checked decision.
5. **How much context an error carries depends on the situation.** C# has no good way to attach a
   trace to an error value, so the origin is reported by logging where the error is handled, under
   the class's `ILogger<T>` category, with the error's fields as structured properties. Caller-info
   attributes on every error record cost more in API noise than they give
   ([unions reference](unions.md#caller-info-attributes-on-case-records)).

## 3. Where unions are not the tool

1. **Absence is a nullable return.** A lookup whose only failure is "not there" returns `User?`,
   because that is the C# community's convention for absence of data. Nullable warnings are build
   errors in this repository, so a caller cannot dereference the result unchecked.
2. **`bool TryX(out T)` is for API reasons only,** such as a framework contract: implementing
   `IParsable<T>` requires a static `TryParse`. Performance alone is not a reason; allocation is
   measured before it is optimized.
3. **An object that records the first failure suits writers, builders and parsers.** It turns later
   calls into no-ops and reports once at the end, as in Rob Pike's
   [Errors are values](https://go.dev/blog/errors-are-values). It fits where the calls are alike and
   skipping the rest after a failure is harmless, never where steps have side effects.
4. **No failure kind always throws.** Each adapter around code we don't own decides, in its context,
   whether a failure becomes a value some caller can act on or keeps throwing because nothing can.
5. **`Result<T, E>` is a local helper, not the return type of every operation.** It earns its place
   in a long pipeline of steps that share one error type
   ([patterns, section 14](error-handling-patterns.md#14-resultt-e-avoid-as-the-general-return-type)).
6. **Closed record hierarchies are not used.**
