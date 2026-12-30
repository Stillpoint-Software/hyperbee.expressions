# Hyperbee.Expressions: async, yield, foreach and using for .NET expression trees

`Hyperbee.Expressions` adds the parts of C# that `System.Linq.Expressions` lacks: `await`, `yield return`, `for`, `foreach`, `while`,
`using`, string formatting and dependency injection. You build a tree from these nodes, compile it to a delegate, and call it.

`BlockAsync` and `BlockEnumerable` become real state machines, as in C#. An `await` in a tree doesn't block a thread.

```
dotnet add package Hyperbee.Expressions
```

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

Targets `net11.0`, `net10.0` and `netstandard2.1`. A project on .NET 8 or 9 uses the `netstandard2.1` build. MIT licensed.

Native AOT is not supported yet for `BlockAsync` and `BlockEnumerable`.

[Documentation](https://stillpoint-software.github.io/hyperbee.expressions/) ·
[Expression types](https://stillpoint-software.github.io/hyperbee.expressions/expressions/expressions.html) ·
[Comparison](https://stillpoint-software.github.io/hyperbee.expressions/comparison.html)

## When to use it

**Use Hyperbee.Expressions when:**

- An expression tree has to `await`, or has to produce a lazy sequence. The C# compiler refuses an `async` lambda as an expression tree, and
  `System.Linq.Expressions` has no node for `await` or `yield`.
- You generate code at runtime, such as handlers, pipelines, mappers or rules, and want loops and `using` without writing labels and
  `try`/`finally` by hand.
- You want to choose the compiler. The trees run with `Expression.Compile()`, its interpreter,
  [FastExpressionCompiler](https://github.com/dadhi/FastExpressionCompiler) and the
  [Hyperbee Expression Compiler](https://github.com/Stillpoint-Software/hyperbee.expressions.compiler).

**What you get:**

- **Trees that read like the C# they stand for.** `ForEach`, `Using`, `Await` and `YieldReturn` are nodes, and they nest in each other and in
  standard expressions.
- **`await` and `yield` in one library.** Both work inside loops, conditions and `try` blocks.
- **Speed close to C#.** An async function with three completed awaits took 54 ns with FastExpressionCompiler, and 33 ns as a C# `async` method.
  See the [comparison](https://stillpoint-software.github.io/hyperbee.expressions/comparison.html).
- **Services and configuration in the tree.** `Inject<T>()` and `ConfigurationValue<T>( key )` get their values from the provider you compile with.
- **A path from text to delegate.** [Hyperbee.XS](https://github.com/Stillpoint-Software/hyperbee.xs) is a C#-like scripting language that compiles to
  these expressions.

## What it adds

| C# | Expression | |
| -- | ---------- | - |
| `async` block | [`BlockAsync( ... )`](https://stillpoint-software.github.io/hyperbee.expressions/expressions/async-block.html) | A `Task` or `Task<T>` |
| `await` | [`Await( task )`](https://stillpoint-software.github.io/hyperbee.expressions/expressions/await.html) | Any awaitable type |
| Iterator | [`BlockEnumerable( ... )`](https://stillpoint-software.github.io/hyperbee.expressions/expressions/enumerable-block.html) | A lazy `IEnumerable<T>` |
| `yield return`, `yield break` | [`YieldReturn( value )`, `YieldBreak()`](https://stillpoint-software.github.io/hyperbee.expressions/expressions/yield.html) | |
| `for` | [`For( init, test, iteration, body )`](https://stillpoint-software.github.io/hyperbee.expressions/expressions/for.html) | With break and continue |
| `foreach` | [`ForEach( collection, item, body )`](https://stillpoint-software.github.io/hyperbee.expressions/expressions/foreach.html) | Disposes the enumerator |
| `while` | [`While( test, body )`](https://stillpoint-software.github.io/hyperbee.expressions/expressions/while.html) | |
| `using` | [`Using( variable, disposable, body )`](https://stillpoint-software.github.io/hyperbee.expressions/expressions/using.html) | |
| `string.Format` | [`StringFormat( format, args )`](https://stillpoint-software.github.io/hyperbee.expressions/expressions/string-format.html) | |
| Service lookup | [`Inject<T>()`](https://stillpoint-software.github.io/hyperbee.expressions/expressions/inject.html) | From an `IServiceProvider` |
| Configuration | [`ConfigurationValue<T>( key )`](https://stillpoint-software.github.io/hyperbee.expressions/expressions/configuration-value.html) | From an `IConfiguration` |
| Debug callback | [`Debug( action, args )`](https://stillpoint-software.github.io/hyperbee.expressions/expressions/debug.html) | |

An `Await` works inside loops, conditions, `switch`, `try`, `catch` and `finally`, and as a part of a larger expression.

## Examples

### Yield a sequence

```csharp
using System.Linq.Expressions;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

var i = Variable( typeof( int ), "i" );

var body = BlockEnumerable(
    [i],
    For( Assign( i, Constant( 0 ) ), LessThan( i, Constant( 3 ) ), PostIncrementAssign( i ),
        YieldReturn( Multiply( i, i ) )
    )
);

var squares = Lambda<Func<IEnumerable<int>>>( body ).Compile();
var result = string.Join( ", ", squares() ); // 0, 1, 4
```

### Loop over a collection and await

```csharp
using System.Linq.Expressions;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

Func<int, Task<int>> getPrice = async id =>
{
    await Task.Delay( 1 );
    return id * 10;
};

var id = Variable( typeof( int ), "id" );
var sum = Variable( typeof( int ), "sum" );

var body = BlockAsync(
    [sum],
    ForEach( Constant( new[] { 1, 2, 3 } ), id,
        AddAssign( sum, Await( Invoke( Constant( getPrice ), id ) ) )
    ),
    sum
);

var total = await Lambda<Func<Task<int>>>( body ).Compile()(); // 60
```

### Dispose a resource

```csharp
using System.Linq.Expressions;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

var reader = Variable( typeof( StringReader ), "reader" );

var body = Using(
    reader,
    New( typeof( StringReader ).GetConstructor( [typeof( string )] )!, Constant( "first\nsecond" ) ),
    Call( reader, "ReadLine", null )
);

var result = Lambda<Func<string>>( body ).Compile()(); // first
```

## Faster with the Hyperbee Expression Compiler

The [Hyperbee Expression Compiler](https://github.com/Stillpoint-Software/hyperbee.expressions.compiler) (HEC) is an optional package that replaces
`lambda.Compile()`:

```
dotnet add package Hyperbee.Expressions.Compiler
```

```csharp
using System.Linq.Expressions;
using Hyperbee.Expressions.Compiler;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

var lambda = Lambda<Func<Task<int>>>( BlockAsync( Await( Constant( Task.FromResult( 42 ) ) ) ) );

var run = HyperbeeCompiler.Compile( lambda ); // instead of lambda.Compile()
var result = await run(); // 42
```

In the [compiler's benchmarks](https://stillpoint-software.github.io/hyperbee.expressions.compiler/performance.html):

- **An async or enumerable block runs 14-23x as fast** as with the System compiler when it doesn't suspend. When it does suspend, scheduling takes most
  of the time, and all compilers take about the same.
- **It compiles faster too**, from 35% faster for an async block with captured variables to 2.1x as fast for an enumerable block.

## Packages

| Package | What it has | Targets |
| ------- | ----------- | ------- |
| [Hyperbee.Expressions](https://www.nuget.org/packages/Hyperbee.Expressions) | The expressions above | `net11.0`, `net10.0`, `netstandard2.1` |
| [Hyperbee.Expressions.Lab](https://www.nuget.org/packages/Hyperbee.Expressions.Lab) | Experimental: HTTP fetch, JSON, JSONPath, map and reduce | `net11.0`, `net10.0`, `netstandard2.1` |
| [Hyperbee.Expressions.Abstractions](https://www.nuget.org/packages/Hyperbee.Expressions.Abstractions) | The contracts that a compiler implements. The other packages bring it with them | `net11.0`, `net10.0`, `netstandard2.1` |

.NET 8 and 9 reached end of support on 2026-11-10. The `netstandard2.1` builds are there for projects that still use them.

To build this repository, install the .NET 11 SDK. It covers every target.

## Documentation

- [Expression types](https://stillpoint-software.github.io/hyperbee.expressions/expressions/expressions.html)
- [Comparison with System.Linq.Expressions and DotNext](https://stillpoint-software.github.io/hyperbee.expressions/comparison.html)
- [Runtime options](https://stillpoint-software.github.io/hyperbee.expressions/configuration/runtime-options.html)
- [Dependency injection](https://stillpoint-software.github.io/hyperbee.expressions/configuration/dependency-injection.html)
- [Lab](https://stillpoint-software.github.io/hyperbee.expressions/lab/lab.html)
- [`llms.txt`](https://stillpoint-software.github.io/hyperbee.expressions/llms.txt), an index of these pages for AI tools

## Credits

- Sergey Tepliakov, for [Dissecting the async methods in C#](https://devblogs.microsoft.com/premier-developer/dissecting-the-async-methods-in-c/)
- [FastExpressionCompiler](https://github.com/dadhi/FastExpressionCompiler) by Maksim Volkau :heart:
- [Starlight](https://starlight.astro.build/), the documentation theme

## Contributing

See the [contributing guide](https://github.com/Stillpoint-Software/.github/blob/main/.github/CONTRIBUTING.md).

## License

Licensed under the [MIT License](https://github.com/Stillpoint-Software/hyperbee.expressions/blob/main/LICENSE).
