---
layout: default
title: Inject
parent: Expressions
nav_order: 11
description: "Resolve a service from an IServiceProvider inside a .NET expression tree, with keys and defaults."
---

# Inject

`InjectExpression` gets a service from an `IServiceProvider`. It is the expression tree equivalent of
`IServiceProvider.GetRequiredService<T>()`.

`lambda.Compile( serviceProvider )` gives the provider to every `InjectExpression` in the tree. The service itself
is resolved each time the delegate runs, so a transient service is a new object for each call.

---

## Factory Methods

```csharp
using static Hyperbee.Expressions.ExpressionExtensions;
```

| Overload | Description |
|----------|-------------|
| `Inject( Type type, IServiceProvider sp, string key = null, Expression defaultValue = null )` | Resolve by type with provider |
| `Inject( Type type, string key = null, Expression defaultValue = null )` | Resolve by type -- provider supplied at compile time |
| `Inject<T>( IServiceProvider sp, string key = null, Expression defaultValue = null )` | Generic resolve with provider |
| `Inject<T>( string key = null, Expression defaultValue = null )` | Generic resolve -- provider supplied at compile time |

---

## Usage

### Inject at Compile Time

Supply the `IServiceProvider` when you compile, so that the code that builds the tree doesn't need it.
A tree keeps the first provider that it gets. Build a new tree for another container.

```csharp
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

// Build the tree (no IServiceProvider yet)
var injected = Inject<IMyService>();

var expr = Block(
    Call( injected, typeof(IMyService).GetMethod("Execute")! )
);

var lambda = Lambda<Action>( expr );

// Compile with the service provider
var fn = lambda.Compile( serviceProvider );
fn();
```

### Inject with a Named Key

```csharp
// Keyed services (requires .NET 8 / IKeyedServiceProvider)
var service = Inject<IMyService>( key: "primary" );
```

### Inject with a Default Value

```csharp
// Falls back to defaultValue if the service is not registered
var service = Inject<IMyService>(
    defaultValue: Constant( new NoopMyService() )
);
```

### Inject by Type

```csharp
var service = Inject( typeof(IMyService) );
```

---

## Compiling with a Service Provider

```csharp
// Extension method on LambdaExpression
public static TResult Compile<TResult>(
    this Expression<TResult> expression,
    IServiceProvider serviceProvider,
    bool preferInterpretation = false )
```

This walks the expression tree, finds all `IDependencyInjectionExpression` nodes (including `InjectExpression`
and `ConfigurationExpression`), sets the provider on a copy of each, then compiles the result with the System
compiler. For another compiler, pass the provider to `Inject<T>( serviceProvider )` when you build the tree.

---

## Notes

- `InjectExpression` implements `IDependencyInjectionExpression`, which is the marker interface used
  by `Compile(serviceProvider)` to find all nodes that need a provider.
- Without an `IServiceProvider`, compiling throws `InvalidOperationException`, also when there is a `defaultValue`.
- When the service isn't registered and there is no `defaultValue`, the delegate throws `InvalidOperationException`
  when it runs.
- The type can be a struct, and `defaultValue` can have any type that is assignable to the service type.
- See [Configuration Value](configuration-value.md) for `IConfiguration` access.
- See [Dependency Injection](../configuration/dependency-injection.md) for the full DI compilation pattern.
