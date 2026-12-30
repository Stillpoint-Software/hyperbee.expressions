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

### Types that are not public

Some state machines get a dynamic assembly of their own, whichever provider you use. The runtime doesn't load them
from another assembly, because they need a type that is not public. This happens when a block:

- awaits a `Task<T>` or a `ValueTask<T>` of a private or internal type
- keeps a private or internal struct in a variable
- yields values of a private or internal type

The name of that assembly is the name of the provider's assembly with `.NonPublic` after it. It is collectible when
the provider's assembly is. All other state machines go where the provider says.

---

## Built-in Providers

### DefaultModuleBuilderProvider

Emits state machine types into long-lived, non-collectible dynamic assemblies. This is the default.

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

Emits state machine types into collectible assemblies of its own. The runtime unloads each after nothing refers to the
provider, the types in it, or a delegate or object made from them. Keep the provider for as long as you use the delegates.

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
  implementation. The built-in providers have separate modules for each `ModuleKind`, and start a new one after 100
  uses, because .NET takes longer to create a type in a module that already has many. A provider of your own that
  keeps thousands of types in one module gets slower in the same way.
- An application that compiles expressions in response to input keeps adding types to the default assemblies. Use a
  `CollectibleModuleBuilderProvider` there, so that the memory can be reclaimed.
- `ModuleKind` is passed to the provider to allow routing `Async` and `Enumerable` state machines
  to different modules if needed.
