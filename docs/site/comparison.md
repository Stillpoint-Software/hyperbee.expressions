---
layout: default
title: Comparison
nav_order: 1.5
description: "What System.Linq.Expressions, Hyperbee.Expressions and DotNext.Metaprogramming can express, how fast each is, and when to choose each."
---

# Comparison with System.Linq.Expressions and DotNext

.NET has expression trees in `System.Linq.Expressions`. They have no node for `await` or `yield`, and the C# compiler
refuses to turn an `async` lambda into one. `Hyperbee.Expressions` and
[DotNext.Metaprogramming](https://dotnet.github.io/dotNext/features/metaprogramming/index.html) both add to them.

- **Choose `System.Linq.Expressions` alone** when the tree is synchronous and simple. It needs no package.
- **Choose Hyperbee.Expressions** when you compose trees from nodes, need `yield`, or compile with something else than
  `Expression.Compile()`.
- **Choose DotNext** when you prefer to write statements in callbacks, or need `await foreach`, `await using`, `lock` or pattern
  matching as ready-made statements.
- **Choose C#** when the code is known at build time.
- **Choose [Hyperbee.XS](https://github.com/Stillpoint-Software/hyperbee.xs)** when the code comes as text.

---

## What each can express

Checked on 2026-12-29 with Hyperbee.Expressions 1.7.18 and DotNext.Metaprogramming 6.18.1.

| | System.Linq.<wbr>Expressions | Hyperbee.<wbr>Expressions | DotNext.<wbr>Metaprogramming |
|-|-------------------------|----------------------|-------------------------|
| `await` | No | Yes | Yes |
| `await` in `try`, `catch` and `finally` | No | Yes | Yes |
| `yield return` | No | Yes | No |
| `for`, `foreach`, `while` | `Loop` with labels | Yes | Yes |
| `using` | `TryFinally` by hand | Yes | Yes |
| `await foreach`, `await using` | No | By hand, from `Await` | Yes |
| `lock`, pattern matching | By hand | By hand | Yes |
| Services and configuration | No | Yes | No |
| How you write it | Nodes | Nodes | Statements in callbacks |
| Targets | Part of .NET | .NET 11, .NET 10, .NET Standard 2.1 | .NET 10 |

### Compilers

Hyperbee.Expressions gave the right result with each of these compilers, on .NET 10 and .NET 11. The test had an `await` that
suspends, one in a loop, one in `try`, `catch` and `finally`, one on each side of `&&`, and a `yield` in a loop.

| Compiler | Hyperbee.Expressions | DotNext async lambda |
|----------|----------------------|----------------------|
| `Expression.Compile()` | Runs | Runs |
| `Compile( preferInterpretation: true )` | Runs | Not checked |
| FastExpressionCompiler 6.0.0 | Runs | `InvalidProgramException` |
| Hyperbee.Expressions.Compiler 1.7.15 | Runs | Not checked |

In DotNext 6.18.1, `CodeGenerator.PostIncrementAssign` and `PreIncrementAssign` left the variable unchanged inside an async lambda, so a
`For` loop that uses one never ended. `CodeGenerator.Assign( i, Add( i, Constant( 1 ) ) )` worked.

---

## The same function in both

Both add up the prices of three items, and wait for each price.

### Hyperbee.Expressions

```csharp
using System.Linq.Expressions;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

Func<int, Task<int>> getPrice = async id => { await Task.Delay( 1 ); return id * 10; };

var item = Variable( typeof(int), "item" );
var sum = Variable( typeof(int), "sum" );

var lambda = Lambda<Func<Task<int>>>( BlockAsync(
    [sum],
    ForEach( Constant( new[] { 1, 2, 3 } ), item,
        AddAssign( sum, Await( Invoke( Constant( getPrice ), item ) ) ) ),
    sum
) );

var total = await lambda.Compile()(); // 60
```

### DotNext.Metaprogramming

```cs
using System.Linq.Expressions;
using DotNext.Linq.Expressions;
using DotNext.Metaprogramming;
using static System.Linq.Expressions.Expression;

Func<int, Task<int>> getPrice = async id => { await Task.Delay( 1 ); return id * 10; };

var lambda = CodeGenerator.AsyncLambda<Func<Task<int>>>( ( _, result ) =>
{
    CodeGenerator.ForEach( Constant( new[] { 1, 2, 3 } ), item =>
        CodeGenerator.Assign( result, Add( result, Invoke( Constant( getPrice ), item ).Await() ) ) );
} );

var total = await lambda.Compile()(); // 60
```

---

## Speed

The time for one call of an async function with three awaits whose tasks are already complete, on .NET 11:

| | Time | Allocated |
|-|-----:|----------:|
| C# `async` method | 33 ns | 79 B |
| Hyperbee.Expressions, FastExpressionCompiler | 54 ns | 191 B |
| Hyperbee.Expressions, `Expression.Compile()` | 521 ns | 247 B |
| DotNext, `Expression.Compile()` | 1,143 ns | 135 B |
| Hyperbee.Expressions, interpreter | 3,020 ns | 1,663 B |

These come from `test/Hyperbee.Expressions.Benchmark`, on an Intel Core i9-9980HK with Windows 11. It was a short run of three
iterations, so read them as rough sizes. .NET 10 gave about the same.

A function that waits for real work spends most of its time in scheduling, and these differences then hardly matter.

For the Hyperbee Expression Compiler, see [its benchmarks](https://stillpoint-software.github.io/hyperbee.expressions.compiler/performance.html).

---

## Limits of Hyperbee.Expressions

- A state machine is a type that is generated at runtime, so `BlockAsync` and `BlockEnumerable` don't suit Native AOT.
- There is no `IAsyncEnumerable<T>` block, and `Using` takes only an `IDisposable`.
- A `Span<T>` or another `ref struct` can't keep its value across an `Await` or a `YieldReturn`, as in C#. Using it up to
  that point works, as in `await F(span[0])`.
- The generated types stay in memory by default. Use a [collectible module](configuration/module-providers.html) when you compile
  many trees.
