---
layout: default
title: Module Providers
parent: Configuration
nav_order: 2
description: "Control which assembly the state machine types are emitted into, and let them be unloaded."
---

# Module Providers

`IModuleBuilderProvider` controls where the dynamic type generated for `AsyncBlockExpression` and
`EnumerableBlockExpression` state machines is emitted. Two built-in implementations are provided.

---

## Interface

```csharp
public interface IModuleBuilderProvider
{
    ModuleBuilder GetModuleBuilder( ModuleKind kind );
}

public enum ModuleKind
{
    Async,
    Enumerable
}
```

A compiler that saves its output to a file names the module itself, because a saved assembly
can't refer to a type that exists only in memory. The provider is not used then. See
`CompileToMethod` in `Hyperbee.Expressions.Compiler`.

---

## Built-in Providers

### DefaultModuleBuilderProvider

Emits state machine types into a long-lived, non-collectible dynamic assembly. This is the default.

```csharp
public sealed class DefaultModuleBuilderProvider : IModuleBuilderProvider
{
    public static readonly DefaultModuleBuilderProvider Instance;
}
```

- **Assembly lifetime:** application lifetime
- **Unloadable:** no
- **Thread-safe:** yes
- **Suitable for:** production use, most scenarios

### CollectibleModuleBuilderProvider

Emits state machine types into a collectible assembly of its own. The runtime unloads it after nothing refers to the
provider, its types, or a delegate or object made from them. Keep the provider for as long as you use the delegates.

```csharp
public sealed class CollectibleModuleBuilderProvider : IModuleBuilderProvider
{
    public CollectibleModuleBuilderProvider();
}
```

- **Assembly lifetime:** until all references are released
- **Unloadable:** yes (`AssemblyBuilderAccess.RunAndCollect`)
- **Thread-safe:** yes
- **Suitable for:** scenarios with many short-lived lambdas, plugin systems, test isolation

---

## Usage

### Default (Implicit)

```csharp
// DefaultModuleBuilderProvider is used automatically -- no configuration needed
var asyncBlock = BlockAsync( Await( Constant( Task.FromResult( 42 ) ) ) );
```

### Collectible Assembly

```csharp
var options = new ExpressionRuntimeOptions
{
    ModuleBuilderProvider = new CollectibleModuleBuilderProvider()
};

var asyncBlock = BlockAsync(
    new Expression[] { Await( Constant( Task.FromResult( 42 ) ) ) },
    options
);
```

### Custom Provider

Implement `IModuleBuilderProvider` to emit types into a specific assembly such as one that
you created with other types:

```csharp
public class MyModuleBuilderProvider : IModuleBuilderProvider
{
    private readonly ModuleBuilder _module;

    public MyModuleBuilderProvider( AssemblyBuilder assembly )
    {
        _module = assembly.DefineDynamicModule( "StateMachines" );
    }

    public ModuleBuilder GetModuleBuilder( ModuleKind kind ) => _module;
}
```

```csharp
// myAssemblyBuilder is your own AssemblyBuilder
var options = new ExpressionRuntimeOptions
{
    ModuleBuilderProvider = new MyModuleBuilderProvider( myAssemblyBuilder )
};
```

---

## Notes

- Each call to `GetModuleBuilder` may return the same or a new `ModuleBuilder` depending on the
  implementation. The built-in providers return one module for each `ModuleKind`.
- An application that compiles expressions in response to input keeps adding types to the default assembly. Use a
  `CollectibleModuleBuilderProvider` there, so that the memory can be reclaimed.
- `ModuleKind` is passed to the provider to allow routing `Async` and `Enumerable` state machines
  to different modules if needed.
