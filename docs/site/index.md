---
layout: default
title: Async, yield, and loops for .NET expression trees
description: "Add async/await, yield return, loops, using and dependency injection to .NET expression trees (System.Linq.Expressions)."
nav_order: 1
tableOfContents: false
hero:
  title: Async and yield for expression trees
  tagline: Adds await, yield return, loops, using, and dependency injection to System.Linq.Expressions.
  image:
    alt: Hyperbee logo
    light: ../starlight/src/assets/hyperbee-light.svg
    dark: ../starlight/src/assets/hyperbee-dark.svg
  actions:
    - text: See the expressions
      link: expressions/expressions.html
      icon: right-arrow
    - text: View on GitHub
      link: https://github.com/Stillpoint-Software/hyperbee.expressions
      icon: external
      variant: minimal
---

`Hyperbee.Expressions` adds the parts of C# that `System.Linq.Expressions` lacks: `await`, `yield return`,
`for`, `foreach`, `while`, `using`, string formatting and dependency injection.

Every type reduces to standard expressions, so the trees run with `Expression.Compile()`, its interpreter,
[FastExpressionCompiler](https://github.com/dadhi/FastExpressionCompiler) and the
[Hyperbee Expression Compiler](https://github.com/Stillpoint-Software/hyperbee.expressions.compiler).

See the [comparison](comparison.html) for what this library does well, what each library can express, and how fast it runs.

---

## Packages

| Package | Description | NuGet |
|---------|-------------|-------|
| `Hyperbee.Expressions` | Core expression extensions | [![NuGet](https://img.shields.io/nuget/v/Hyperbee.Expressions.svg)](https://www.nuget.org/packages/Hyperbee.Expressions) |
| `Hyperbee.Expressions.Abstractions` | Compiler and coroutine contracts | [![NuGet](https://img.shields.io/nuget/v/Hyperbee.Expressions.Abstractions.svg)](https://www.nuget.org/packages/Hyperbee.Expressions.Abstractions) |
| `Hyperbee.Expressions.Lab` | Experimental expressions (fetch, JSON, map/reduce) | [![NuGet](https://img.shields.io/nuget/v/Hyperbee.Expressions.Lab.svg)](https://www.nuget.org/packages/Hyperbee.Expressions.Lab) |

The expression compiler is built and documented in its own repository,
[hyperbee.expressions.compiler](https://github.com/Stillpoint-Software/hyperbee.expressions.compiler).

---

## Getting Started

```
dotnet add package Hyperbee.Expressions
```

All factory methods live in `ExpressionExtensions`. Import them with:

```csharp
using static Hyperbee.Expressions.ExpressionExtensions;
```

---

## Quick Example

```csharp
using System.Linq.Expressions;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

// async ( client, url ) => ( await client.GetStringAsync( url ) ).Length
var client = Parameter( typeof( HttpClient ), "client" );
var url = Parameter( typeof( string ), "url" );

var body = BlockAsync(
    Property( Await( Call( client, "GetStringAsync", null, url ) ), "Length" )
);

var getLength = Lambda<Func<HttpClient, string, Task<int>>>( body, client, url ).Compile();

var length = await getLength( new HttpClient(), "https://example.com" );
```

---

## Expression Types

### Async

| Type | Factory Method | Description |
|------|----------------|-------------|
| [`AsyncBlockExpression`](expressions/async-block.html) | `BlockAsync(...)` | Async code block with generated state machine |
| [`AwaitExpression`](expressions/await.html) | `Await(...)` | Await a task or awaitable |

### Enumerable / Yield

| Type | Factory Method | Description |
|------|----------------|-------------|
| [`EnumerableBlockExpression`](expressions/enumerable-block.html) | `BlockEnumerable(...)` | Enumerable block with generated state machine |
| [`YieldExpression`](expressions/yield.html) | `YieldReturn(...)` / `YieldBreak()` | Yield a value or break from enumeration |

### Loops

| Type | Factory Method | Description |
|------|----------------|-------------|
| [`ForExpression`](expressions/for.html) | `For(...)` | `for` loop with init / test / iteration |
| [`ForEachExpression`](expressions/foreach.html) | `ForEach(...)` | `foreach` loop over any `IEnumerable` |
| [`WhileExpression`](expressions/while.html) | `While(...)` | `while` loop |

### Resource Management

| Type | Factory Method | Description |
|------|----------------|-------------|
| [`UsingExpression`](expressions/using.html) | `Using(...)` | `using` block for `IDisposable` |

### Utilities

| Type | Factory Method | Description |
|------|----------------|-------------|
| [`StringFormatExpression`](expressions/string-format.html) | `StringFormat(...)` | `string.Format` in an expression |
| [`DebugExpression`](expressions/debug.html) | `Debug(...)` | Debug callback for expression trees |
| [`InjectExpression`](expressions/inject.html) | `Inject(...)` | Resolve a service from `IServiceProvider` |
| [`ConfigurationExpression`](expressions/configuration-value.html) | `ConfigurationValue(...)` | Read a value from `IConfiguration` |

---

## Compiler

These expressions are designed to pair with the
[Hyperbee Expression Compiler](https://github.com/Stillpoint-Software/hyperbee.expressions.compiler) (HEC),
an IR-based compiler that emits IL directly in place of `Expression.Compile()`.

In [its benchmarks](https://stillpoint-software.github.io/hyperbee.expressions.compiler/performance.html), HEC compiles
10-46x as fast as the System compiler. An async or enumerable block compiles from 35% faster to 2.1x as fast,
and runs 14-23x as fast when it doesn't suspend. When it does suspend, scheduling takes most of the time, and all
compilers take about the same.

It is optional. HEC plugs in through the contracts in `Hyperbee.Expressions.Abstractions`, so
nothing here depends on it.

```
dotnet add package Hyperbee.Expressions.Compiler
```

Its documentation, benchmarks and architecture live in
[its own repository](https://github.com/Stillpoint-Software/hyperbee.expressions.compiler).

---

## Lab

`Hyperbee.Expressions.Lab` provides experimental expression types for HTTP fetch, JSON parsing, and
collection map/reduce operations.

```
dotnet add package Hyperbee.Expressions.Lab
```

See [Lab](lab/lab.html) for details.

---

## Credits

Special thanks to:

- Sergey Tepliakov -- [Dissecting the async methods in C#](https://devblogs.microsoft.com/premier-developer/dissecting-the-async-methods-in-c/)
- [Fast Expression Compiler](https://github.com/dadhi/FastExpressionCompiler) for improved performance
- [Starlight](https://starlight.astro.build/) for the documentation theme

## Contributing

We welcome contributions! Please see our [Contributing Guide](https://github.com/Stillpoint-Software/.github/blob/main/.github/CONTRIBUTING.md)
for more details.
