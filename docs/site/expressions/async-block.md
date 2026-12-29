---
layout: default
title: Async Block
parent: Expressions
nav_order: 1
description: "Build an async block in a .NET expression tree with BlockAsync, and compile it to a delegate that returns a Task."
---

# Async Block

`AsyncBlockExpression` represents an asynchronous code block. When compiled, it automatically generates
an `IAsyncStateMachine` state machine that executes `AwaitExpression` nodes asynchronously, suspending
and resuming across `await` points.

The block returns `Task` (for void result) or `Task<T>` (when the last expression produces a value).

---

## Factory Methods

```csharp
using static Hyperbee.Expressions.ExpressionExtensions;
```

| Overload | Description |
|----------|-------------|
| `BlockAsync( params Expression[] expressions )` | Block with no local variables |
| `BlockAsync( ParameterExpression[] variables, params Expression[] expressions )` | Block with local variables |
| `BlockAsync( Expression[] expressions, ExpressionRuntimeOptions options )` | Block with runtime options |
| `BlockAsync( ParameterExpression[] variables, Expression[] expressions, ExpressionRuntimeOptions options )` | Block with variables and options |

---

## Usage

### Basic Async Block

```csharp
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

// An async block that awaits two tasks and returns the sum
var a = Variable( typeof(int), "a" );
var b = Variable( typeof(int), "b" );

var asyncBlock = BlockAsync(
    [a, b],
    Assign( a, Await( Constant( Task.FromResult( 10 ) ) ) ),
    Assign( b, Await( Constant( Task.FromResult( 32 ) ) ) ),
    Add( a, b )   // return value: Task<int> with value 42
);

var lambda = Lambda<Func<Task<int>>>( asyncBlock );
var fn = lambda.Compile();
var result = await fn();  // result == 42
```

### Void Async Block

```csharp
// A void async block: returns Task (no result value)
var asyncBlock = BlockAsync(
    Await( Call( typeof(Task).GetMethod("Delay", [typeof(int)]), Constant( 100 ) ) ),
    Call( typeof(Console).GetMethod("WriteLine", [typeof(string)]), Constant( "done" ) )
);

var lambda = Lambda<Func<Task>>( asyncBlock );
var fn = lambda.Compile();
await fn();
```

### With Runtime Options

```csharp
var a = Variable( typeof(int), "a" );
var options = new ExpressionRuntimeOptions { Optimize = false };

var asyncBlock = BlockAsync(
    new[] { a },
    new Expression[]
    {
        Assign( a, Await( Constant( Task.FromResult( 42 ) ) ) ),
        a
    },
    options
);
```

With options, pass the expressions as an array. A collection expression, as in `[a, b]`, doesn't compile there,
because the overloads for arrays and for `ReadOnlyCollection` both accept it.

---

## Type

The `Type` property returns `Task` when the last expression in the block is `void`, or `Task<T>` when
the last expression produces a value of type `T`.

---

## Notes

- Put each `Await` inside a `BlockAsync`, at any depth. An `Await` outside of one blocks the thread until the
  task completes.
- A block needs no await. Without one it runs to its end when called, and its task is complete.
- Variables declared in the block are hoisted to state machine fields to survive suspension points.
- Nested `AsyncBlockExpression` blocks are supported -- each generates its own state machine.
- See [ExpressionRuntimeOptions](../configuration/runtime-options.html) for configuration options.
- See [Await](await.html) for the `Await` factory method.
- A `Span<T>` or another `ref struct` variable can't keep its value across an `Await`, as in C#. Lowering
  fails with an error that names the variable. The same holds for a `Yield` in an enumerable block.
  Using it up to the `Await` is fine, as in `await F(span[0])`, and so is setting it again afterward.
- The filter of a `Catch` can't contain an `Await`, as in C#.
