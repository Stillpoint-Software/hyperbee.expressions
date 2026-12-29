---
layout: default
title: Configuration
has_children: true
nav_order: 3
description: "Options for how Hyperbee.Expressions compiles async and enumerable blocks, and for dependency injection."
---

# Configuration

`Hyperbee.Expressions` provides several extension points for controlling how expression trees are
compiled and executed.

---

## Topics

| Topic | Description |
|-------|-------------|
| [Runtime Options](runtime-options.html) | `ExpressionRuntimeOptions` -- module providers, optimization, diagnostics |
| [Module Providers](module-providers.html) | `IModuleBuilderProvider` -- how dynamic types are generated |
| [Dependency Injection](dependency-injection.html) | Compiling expression trees with `IServiceProvider` |
