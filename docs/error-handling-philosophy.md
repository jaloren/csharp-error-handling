# Error-handling philosophy

Every operation that can fail is written for its failures as carefully as for its success. Whoever
calls it looks at what came back, decides right there what that outcome means, and only then moves
on, so a failed result is never carried forward as if it were a good one. The failure path is part
of the design, read and reviewed like the main path, because that is where a system spends its worst
day.

This page is how to judge any error-handling design in this repository. The
[patterns](error-handling-patterns.md) apply it, and where they disagree with it, this page wins,
including when the usual mechanism serves these beliefs worse than another one would.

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
5. **Work with the language, not against it.** C# cannot stop a caller who is determined to skip a
   failure. We accept that gap rather than build heavy tooling to close it, and rely on clear
   designs and code review to keep it rare.

## 2. Judgment over rules

Context decides most questions, so the patterns give examples and reasons rather than mandates.

1. **No error shape fits every domain.** Within one domain, a single error shape is often right. A
   shape can sometimes serve several related domains, though that is rarer. A shape for every
   domain, a common error type or interface that all failures must fit, is tempting and never works,
   because what an error means and what a caller can do about it depend on where it happens. Code
   that asks a question across kinds of failure, such as whether a retry could help, asks each kind
   explicitly.
2. **What a layer does with an error depends on the domain:** recover, translate it into the
   layer's own terms, pass it up, or a mix of these. No single rule fits every layer.
3. **Ignoring a failure is fine when it is a decision.** Sometimes only success matters: use the
   result if it is there and do nothing otherwise. What matters is that someone chose to ignore the
   failure, and the code shows that choice, rather than the failure going unnoticed.
4. **Callers must be able to tell failures apart when it matters.** How finely failures are
   distinguished is chosen per context. Treating them as one is fine where every caller handles them
   alike; telling them apart, with the compiler confirming each kind is handled, must always be
   possible where callers need to respond differently.
5. **Passing an error up unchanged is a decision too.** Restating a failure in the caller's terms
   without losing what it says is not dodging it.
6. **An error carries the context its handler needs.** How much that is depends on the situation.
   Explaining where an error came from is the job of whoever handles it, through the system's normal
   reporting, not something every error drags along with it.

## 3. Choosing the mechanism

Use the simplest mechanism that still makes the failure impossible to overlook.

1. **Absence is a nullable return.** A lookup whose only failure is "not there" returns a nullable
   value, because that is the C# convention for absent data. Nullable warnings are build errors in
   this repository, so a caller cannot use the result unchecked.
2. **A try-method is a good choice when all of these hold:**
   - the operation is synchronous, since async methods cannot have `out` parameters;
   - it can fail in only one way, and the caller does not need to know why, as with parsing a
     string or looking up a key;
   - failing is an ordinary outcome the caller expects to branch on.

   When the caller needs the reason, when there is more than one way to fail, or when the operation
   is async, return a type that lists the failures instead. Speed is not a reason to pick a
   try-method.
3. **For a run of similar steps, an object can remember the first failure.** Writing a file or
   building a document often takes many calls in a row. Rather than checking each one, the object
   stops doing work after the first failure and reports it once at the end. Use this only where
   skipping the remaining steps is harmless, never where a step changes something outside the
   object, such as sending a message or charging a card.
4. **Code that wraps a library decides which of its exceptions become values.** No kind of failure
   is on a fixed always-throw list. If some caller could do something useful with a failure, the
   wrapper returns it as a value; if no caller could, the wrapper lets it throw.
5. **A generic result wrapper is a local helper,** for a long pipeline of steps that share one error
   type, not the return type of every operation.
