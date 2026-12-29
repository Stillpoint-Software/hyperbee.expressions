---
layout: default
title: Using
parent: Expressions
nav_order: 8
description: "Dispose of an IDisposable in a .NET expression tree with Using."
---

# Using

`UsingExpression` represents a `using` statement that acquires an `IDisposable` resource, executes
a body, and guarantees disposal in a `try/finally` block regardless of exceptions. It is equivalent to:

```csharp
using ( var resource = disposable )
    body;
```

---

## Factory Methods

```csharp
using static Hyperbee.Expressions.ExpressionExtensions;
```

| Overload | Description |
|----------|-------------|
| `Using( ParameterExpression variable, Expression disposable, Expression body )` | Named variable, disposable expression, and body |
| `Using( Expression disposable, Expression body )` | Anonymous disposable -- no variable binding |

---

## Usage

### Dispose a Resource

```csharp
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

// Equivalent to: using ( var reader = new StringReader( "first\nsecond" ) ) { reader.ReadLine() }
var reader = Variable( typeof(StringReader), "reader" );

var usingExpr = Using(
    reader,
    New( typeof(StringReader).GetConstructor([typeof(string)])!, Constant( "first\nsecond" ) ),
    Call( reader, typeof(StringReader).GetMethod("ReadLine")! )
);

var lambda = Lambda<Func<string>>( usingExpr );
var fn = lambda.Compile();
var result = fn();   // "first", and the reader is disposed
```

### Anonymous Using (No Variable)

```csharp
// When you don't need to reference the resource inside the body
var usingExpr = Using(
    New( typeof(MemoryStream).GetConstructor(Type.EmptyTypes)! ),  // disposable
    Call( typeof(Console).GetMethod("WriteLine", [typeof(string)])!, Constant( "working" ) )
);
```

### Nested Using

```csharp
// The inner resource is disposed first
var stream = Variable( typeof(MemoryStream), "stream" );
var reader = Variable( typeof(StreamReader), "reader" );

var usingExpr = Using(
    stream,
    New( typeof(MemoryStream).GetConstructor([typeof(byte[])])!, Constant( "text"u8.ToArray() ) ),
    Using(
        reader,
        New( typeof(StreamReader).GetConstructor([typeof(Stream)])!, stream ),
        Call( reader, typeof(StreamReader).GetMethod("ReadToEnd")! )
    )
);
```

### Inside an Async Block

```csharp
var reader = Variable( typeof(StringReader), "reader" );

var asyncBlock = BlockAsync(
    Using(
        reader,
        New( typeof(StringReader).GetConstructor([typeof(string)])!, Constant( "some text" ) ),
        Await( Call( reader, typeof(StringReader).GetMethod("ReadToEndAsync", Type.EmptyTypes)! ) )
    )
);
```

---

## Notes

- Disposal is guaranteed even if the body throws an exception (wrapped in `try/finally`).
- If `disposable` evaluates to `null`, no exception is thrown -- null is checked before calling `Dispose()`.
- The `variable` parameter (when provided) is bound to the value of `disposable` and is accessible
  inside `body`. It must match the type of `disposable`.
- Only `IDisposable` is supported. For a type that has only `IAsyncDisposable`, `Using` throws `ArgumentException`.
  Await its `DisposeAsync()` in a `TryFinally` instead.
