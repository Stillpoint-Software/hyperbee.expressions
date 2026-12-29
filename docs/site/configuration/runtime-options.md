---
layout: default
title: Runtime Options
parent: Configuration
nav_order: 1
description: "ExpressionRuntimeOptions: choose where state machine types go, turn off optimization, and see the generated state machine."
---

# Runtime Options

`ExpressionRuntimeOptions` configures how `AsyncBlockExpression` and `EnumerableBlockExpression`
generate their state machines. Pass an instance to the `BlockAsync(...)` or `BlockEnumerable(...)`
factory methods.

---

## Properties

```csharp
public class ExpressionRuntimeOptions
{
    public IModuleBuilderProvider ModuleBuilderProvider { get; init; }
    public bool Optimize { get; init; } = true;
    public bool EmitMoveNextIntoType { get; init; } = true;
    public Action<string> SourceHandler { get; init; }
}
```

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `ModuleBuilderProvider` | `IModuleBuilderProvider` | `DefaultModuleBuilderProvider.Instance` | Controls where the generated dynamic type is emitted |
| `Optimize` | `bool` | `true` | Enables state graph optimizations (goto elimination, dead state removal). Set to `false` to preserve the raw lowered graph for debugging |
| `EmitMoveNextIntoType` | `bool` | `true` | Lets a compiler that can do so emit the body into the state machine type, which runs faster. Set to `false` to keep the body in a delegate, as the System compiler always does |
| `SourceHandler` | `Action<string>` | `null` | When set, receives the `DebugView` string of the generated state machine expression before compilation |

---

## Usage

### Default (No Options)

```csharp
// Options are optional -- defaults are suitable for production use
var asyncBlock = BlockAsync(
    Await( Constant( Task.FromResult( 42 ) ) )
);
```

### Disable Optimization

```csharp
var options = new ExpressionRuntimeOptions { Optimize = false };

var asyncBlock = BlockAsync(
    new Expression[] { Await( Constant( Task.FromResult( 42 ) ) ) },
    options
);
```

Disable optimization when you need to inspect the raw state machine structure, or when debugging
unexpected compilation behavior.

### Capture the State Machine Expression

```csharp
var options = new ExpressionRuntimeOptions
{
    SourceHandler = debugView => File.WriteAllText( "statemachine.txt", debugView )
};

var asyncBlock = BlockAsync(
    new Expression[] { Await( Constant( Task.FromResult( 42 ) ) ) },
    options
);

// Compiling this block writes the state machine DebugView to disk
var lambda = Lambda<Func<Task<int>>>( asyncBlock );
lambda.Compile();
```

### Collectible Assembly

```csharp
// Use CollectibleModuleBuilderProvider if the generated type must be unloadable
var options = new ExpressionRuntimeOptions
{
    ModuleBuilderProvider = new CollectibleModuleBuilderProvider()
};
```

See [Module Providers](module-providers.html) for details.

---

## Notes

- The properties can't change after you create the options, so blocks can share one instance.
- `SourceHandler` is called when a block is compiled for the first time.
- Optimization is a state graph pass (`StateOptimizer`) that runs after lowering, not an IR pass.
  It is unrelated to `Hyperbee.Expressions.Compiler` IR optimizations.
