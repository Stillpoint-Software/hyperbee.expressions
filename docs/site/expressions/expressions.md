---
layout: default
title: Expressions
has_children: true
nav_order: 2
description: "All expression types of Hyperbee.Expressions and their factory methods: async, yield, loops, using and more."
---

# Expressions

`Hyperbee.Expressions` provides custom expression types that extend the standard .NET expression tree model
with language constructs not natively available in `System.Linq.Expressions`.

All types reduce to standard expressions via `Expression.Reduce()`, making them compatible with any
expression visitor or compiler that accepts `LambdaExpression`.

---

## Factory Methods

All factory methods are static members of `ExpressionExtensions`. Import them with:

```csharp
using static Hyperbee.Expressions.ExpressionExtensions;
```

---

## Expression Types

| Expression | Factory | Description |
|------------|---------|-------------|
| [Async Block](async-block.html) | `BlockAsync(...)` | Async code block with state machine |
| [Enumerable Block](enumerable-block.html) | `BlockEnumerable(...)` | Yield-returning enumerable block |
| [Await](await.html) | `Await(...)` | Await a task or awaitable |
| [Yield](yield.html) | `YieldReturn(...)` / `YieldBreak()` | Yield a value or end enumeration |
| [For](for.html) | `For(...)` | `for` loop |
| [ForEach](foreach.html) | `ForEach(...)` | `foreach` loop |
| [While](while.html) | `While(...)` | `while` loop |
| [Using](using.html) | `Using(...)` | Scoped resource disposal |
| [String Format](string-format.html) | `StringFormat(...)` | Formatted string construction |
| [Debug](debug.html) | `Debug(...)` | Debug callback |
| [Inject](inject.html) | `Inject(...)` | Service resolution via `IServiceProvider` |
| [Configuration Value](configuration-value.html) | `ConfigurationValue(...)` | `IConfiguration` value access |
