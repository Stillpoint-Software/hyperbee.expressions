---
layout: default
title: Await
parent: Expressions
nav_order: 3
description: "Await a Task, ValueTask or other awaitable in a .NET expression tree, with or without the captured context."
---

# Await

`AwaitExpression` represents an `await` operation inside an `AsyncBlockExpression`. It suspends
execution until the awaitable completes, then resumes with the result.

Any awaitable type is supported -- `Task`, `Task<T>`, `ValueTask`, `ValueTask<T>`, or any type
that provides a `GetAwaiter()` method returning an `INotifyCompletion` implementation.

---

## Factory Method

```csharp
using static Hyperbee.Expressions.ExpressionExtensions;
```

```csharp
AwaitExpression Await( Expression expression, bool configureAwait = false )
```

| Parameter | Type | Description |
|-----------|------|-------------|
| `expression` | `Expression` | An expression that produces an awaitable (`Task`, `Task<T>`, `ValueTask<T>`, etc.) |
| `configureAwait` | `bool` | The value for `.ConfigureAwait( ... )`. With `true`, the block resumes on the captured context. Default: `false` |

---

## Usage

### Await a Task

```csharp
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

var result = Variable( typeof(string), "result" );

var asyncBlock = BlockAsync(
    [result],
    Assign( result, Await( Call( typeof(MyService).GetMethod("FetchAsync") ) ) ),
    result
);

var lambda = Lambda<Func<Task<string>>>( asyncBlock );
```

### Resume on the Captured Context

An `Await` uses `.ConfigureAwait( false )` unless you ask for something else. In C# the default is the other way
around. Pass `configureAwait: true` when the code after the await needs the context of the caller, such as the UI thread:

```csharp
var asyncBlock = BlockAsync(
    Await(
        Call( typeof(Task).GetMethod("Delay", [typeof(int)]), Constant( 500 ) ),
        configureAwait: true   // .ConfigureAwait( true )
    )
);
```

### Await ValueTask

```csharp
// Awaiting ValueTask<int>
var result = Variable( typeof(int), "result" );

var asyncBlock = BlockAsync(
    [result],
    Assign( result, Await( Call( typeof(MyService).GetMethod("GetValueTaskAsync") ) ) )
);
```

---

## Type

The `Type` property returns the result type of the awaitable:
- `Task` and `ValueTask` -> `void`
- `Task<T>` -> `T`
- `ValueTask<T>` -> `T`

A constant that holds a task without a result is `void` too, as in `Await( Constant( Task.CompletedTask ) )`.

---

## Notes

- Put each `Await` inside a `BlockAsync`. Outside of one it blocks the thread until the task completes.
- The enclosing `BlockAsync` wraps all awaited continuations in the generated state machine.
- An expression with an `Await` in it evaluates its operands in the same order as one without. In
  `f() + await x`, `f` is called first.
- `AndAlso`, `OrElse` and `Coalesce` do not evaluate an `Await` on their right side when the left
  side settles the result.
- See [Async Block](async-block.html) for the enclosing block type.
