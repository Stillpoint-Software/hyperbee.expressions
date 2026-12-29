---
layout: default
title: Dependency Injection
parent: Configuration
nav_order: 3
description: "Compile an expression tree with an IServiceProvider, and inject the expression compiler itself."
---

# Dependency Injection

`Hyperbee.Expressions` supports dependency injection through two mechanisms:

1. **Expression-level injection** -- `InjectExpression` and `ConfigurationExpression` get an `IServiceProvider`
   when the tree is compiled, and use it when the delegate runs.

2. **Compiler-level injection** -- `IExpressionCompiler` is a DI-friendly interface for injectable
   compilation, with built-in implementations for the System compiler and HEC.

---

## Compiling with a Service Provider

The `Compile(serviceProvider)` extension method walks an expression tree, gives the provider to all
`IDependencyInjectionExpression` nodes, and compiles the result with the System compiler, or with the compiler that you give it.

```csharp
// Extension methods on LambdaExpression
public static TResult Compile<TResult>(
    this Expression<TResult> expression,
    IServiceProvider serviceProvider,
    bool preferInterpretation = false )

public static Delegate Compile(
    this LambdaExpression expression,
    IServiceProvider serviceProvider,
    bool preferInterpretation = false )

// The same, with a compiler of choice
public static TDelegate Compile<TDelegate>(
    this Expression<TDelegate> expression,
    IServiceProvider serviceProvider,
    IExpressionCompiler compiler ) where TDelegate : Delegate

public static Delegate Compile(
    this LambdaExpression expression,
    IServiceProvider serviceProvider,
    IExpressionCompiler compiler )
```

### Example

```csharp
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

// Build the tree with DI-dependent expressions
var service = Inject<IGreetingService>();
var config  = ConfigurationValue<string>( "App:Greeting" );

var expr = Block(
    Call(
        typeof(Console).GetMethod("WriteLine", [typeof(string)])!,
        Call( service, typeof(IGreetingService).GetMethod("Greet")! )
    )
);

var lambda = Lambda<Action>( expr );

// Compile: Inject and ConfigurationValue nodes get the container
var fn = lambda.Compile( serviceProvider );
fn();
```

### With another compiler

```csharp
var fn = lambda.Compile( serviceProvider, HyperbeeExpressionCompiler.Instance );
```

Give the provider and the compiler in one call. `Compile( serviceProvider )` does not change the tree, so
compiling the same tree afterwards with `HyperbeeCompiler.Compile( lambda )` has no provider, and throws
"Service provider is not available" when the tree needs one.

---

## IExpressionCompiler

`IExpressionCompiler` is a DI-friendly interface that abstracts the compilation act. Register an
implementation in the container to make the compiler injectable.

```csharp
public interface IExpressionCompiler
{
    Delegate Compile( LambdaExpression lambda );
    TDelegate Compile<TDelegate>( Expression<TDelegate> lambda ) where TDelegate : Delegate;
    Delegate? TryCompile( LambdaExpression lambda );
    TDelegate? TryCompile<TDelegate>( Expression<TDelegate> lambda ) where TDelegate : Delegate;
}
```

### Built-in Implementations

| Class | Package | Description |
|-------|---------|-------------|
| `SystemExpressionCompiler` | `Hyperbee.Expressions` | Wraps `LambdaExpression.Compile()` |
| `HyperbeeExpressionCompiler` | `Hyperbee.Expressions.Compiler` | Wraps `HyperbeeCompiler.Compile()` |

### Registering in DI

```csharp
using Hyperbee.Expressions.Compiler;

// Use the System compiler (default)
services.AddSingleton<IExpressionCompiler>( SystemExpressionCompiler.Instance );

// Use the Hyperbee compiler
services.AddSingleton<IExpressionCompiler>( HyperbeeExpressionCompiler.Instance );
```

### Using IExpressionCompiler

```csharp
public class MyPipelineBuilder
{
    private readonly IExpressionCompiler _compiler;

    public MyPipelineBuilder( IExpressionCompiler compiler )
    {
        _compiler = compiler;
    }

    public Func<int> Build( Expression<Func<int>> lambda )
    {
        return (Func<int>) _compiler.Compile( lambda );
    }
}
```

---

## IDependencyInjectionExpression

Custom expression types that need an `IServiceProvider` implement `IDependencyInjectionExpression`:

```csharp
public interface IDependencyInjectionExpression
{
    void SetServiceProvider( IServiceProvider serviceProvider );
}
```

The `Compile(serviceProvider)` extension finds all nodes implementing this interface, makes a copy of
each, and calls `SetServiceProvider` on the copy before compiling. Implement it in custom expressions to
participate in the same resolution pattern.

---

## Notes

- One tree can be compiled with different providers, also at the same time. `Compile(serviceProvider)` does
  not change the tree, and each delegate keeps the provider that it was compiled with. A provider or
  configuration given when the tree is built, as in `Inject<T>( provider )`, is always the one used.
- A service is resolved, and a configuration value is read, each time the delegate runs.
- The provider reaches an expression inside a custom expression only if the `VisitChildren` of the custom one
  returns a new expression for changed children.
- `SystemExpressionCompiler.Instance` and `HyperbeeExpressionCompiler.Instance` are singletons --
  safe to register as `Singleton` in the container.
- See [Inject](../expressions/inject.html) for `InjectExpression` factory methods.
- See [Configuration Value](../expressions/configuration-value.html) for `ConfigurationExpression`.
- See the [Hyperbee Expression Compiler](https://github.com/Stillpoint-Software/hyperbee.expressions.compiler)
  repository for `HyperbeeExpressionCompiler` details.
