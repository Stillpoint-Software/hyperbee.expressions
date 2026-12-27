using System.Linq.Expressions;
using System.Text;
using Hyperbee.Expressions.CompilerServices;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// Trees that nest deeper than the stack of one thread can follow, such as a sum of thousands of terms.
/// Both compilers follow them outside of a block, so they have to work inside one too.
/// </summary>
/// <remarks>
/// Each case runs in a process of its own, because a stack overflow ends the process.
/// </remarks>
[TestClass]
public class DeepTreeTests
{
    // As strict as 10,000 levels on the 1 MB that Windows gives a thread, and several times as fast

    private const int StackSize = 512 * 1024;
    private const int Depth = 5_000;
    private const int RunStackSize = 16 * 1024 * 1024;

    private static readonly ParameterExpression X = Variable( typeof( int ), "x" );
    private static readonly Expression One = Constant( 1 );

    private static readonly Dictionary<string, Func<Expression, Expression>> Chains = new()
    {
        ["add"] = start => Nest( start, tree => Add( tree, One ) ),
        ["add on the right"] = start => Nest( start, tree => Add( One, tree ) ),
        ["and"] = start => ToInt( Nest( IsOne( start ), tree => AndAlso( tree, IsOne( X ) ) ) ),
        ["and on the right"] = start => ToInt( Nest( IsOne( start ), tree => AndAlso( IsOne( X ), tree ) ) ),
        ["coalesce"] = start => Coalesce( Nest( Convert( start, typeof( int? ) ), tree => Coalesce( tree, Constant( 2, typeof( int? ) ) ) ), One ),
        ["coalesce on the right"] = start => Coalesce( Nest( Convert( start, typeof( int? ) ), tree => Coalesce( Constant( null, typeof( int? ) ), tree ) ), One ),
        ["negate"] = start => Nest( start, Negate ),
        ["convert"] = start => Nest( start, tree => Convert( Convert( tree, typeof( long ) ), typeof( int ) ) ),
        ["concat"] = start => Property( Nest( Call( start, "ToString", null ), Concat ), "Length" ),
        ["fluent call"] = start => Property( Nest( New( typeof( StringBuilder ).GetConstructor( [typeof( int )] )!, start ), Append ), "Length" ),
        ["condition"] = start => Nest( start, tree => Condition( IsOne( X ), tree, One ) ),
        ["assign"] = start => Nest( start, tree => Assign( X, tree ) ),
        ["span"] = start => Property( Nest( Convert( NewArrayBounds( typeof( int ), start ), typeof( ReadOnlySpan<int> ) ), Slice ), "Length" ),
        ["variable"] = start => Nest( start, tree =>
        {
            var value = Variable( typeof( int ) );
            return Block( [value], Assign( value, tree ), value );
        } ),

        // Each level has another number of nodes, so a check that skips some can't skip the deep one

        ["block of 1"] = start => Nest( start, tree => Block( tree ) ),
        ["block of 2"] = start => Nest( start, tree => BlockOf( 2, tree ) ),
        ["block of 3"] = start => Nest( start, tree => BlockOf( 3, tree ) ),
        ["block of 4"] = start => Nest( start, tree => BlockOf( 4, tree ) ),
        ["block of 5"] = start => Nest( start, tree => BlockOf( 5, tree ) ),
        ["block of 6"] = start => Nest( start, tree => BlockOf( 6, tree ) ),
        ["block of 7"] = start => Nest( start, tree => BlockOf( 7, tree ) ),
        ["block of 8"] = start => Nest( start, tree => BlockOf( 8, tree ) )
    };

    // The JIT takes up to minutes to run a method with these, inside of a block or not

    private static readonly string[] SlowToRun = ["concat", "fluent call", "condition", "span", "variable"];

    private static readonly Dictionary<string, Func<Func<Expression, Expression>, LambdaExpression>> Places = new()
    {
        ["after an await"] = chain => Async( BlockAsync( [X], Assign( X, One ), Wait(), chain( X ) ) ),
        ["around an await"] = chain => Async( BlockAsync( [X], Assign( X, One ), chain( Await( Constant( Task.FromResult( 1 ) ) ) ) ) ),
        ["beside an await"] = chain => Async( BlockAsync( [X], Assign( X, One ), Subtract( Add( chain( X ), Await( Constant( Task.FromResult( 1 ) ) ) ), One ) ) ),
        ["reads an outer variable"] = chain => Async( Block( [X], Assign( X, One ), BlockAsync( Wait(), chain( X ) ) ) ),
        ["in a lambda"] = chain => Async( BlockAsync( [X], Assign( X, One ), Wait(), Invoke( Lambda<Func<int>>( chain( X ) ) ) ) ),
        ["in a loop"] = chain =>
        {
            var index = Variable( typeof( int ), "index" );
            var result = Variable( typeof( int ), "result" );
            var body = Block( Wait(), Assign( result, chain( X ) ) );

            return Async( BlockAsync( [X, result], Assign( X, One ), For( [index], Assign( index, Constant( 0 ) ), LessThan( index, One ), PostIncrementAssign( index ), body ), result ) );
        },
        ["in a yield"] = chain => Lambda<Func<IEnumerable<int>>>( BlockEnumerable( [X], Assign( X, One ), YieldReturn( X ), YieldReturn( chain( X ) ) ) ),
    };

    public static IEnumerable<object[]> Data() =>
        from chain in Chains.Keys
        from compiler in new[] { CompilerType.System, CompilerType.Hyperbee }
        where compiler != CompilerType.System || !chain.StartsWith( "and" ) // .NET's compiler can overflow the stack, also outside of a block
        select new object[] { chain, compiler };

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public void Compile_ShouldFollowADeepTree( string chain, CompilerType compiler )
    {
        HyperbeeCompilerVersion.SkipBefore( "1.7.12", compiler, "A deep tree overflows the stack." );

        ChildProcess.Run( nameof( DeepTreeTests ), chain, compiler.ToString() );
    }

    [TestMethod]
    [DataRow( nameof( ThrowBelowADeepTree ) )]
    [DataRow( nameof( ReduceWithoutFlow ) )]
    public void Reduce_ShouldKeepItsContext_OnANewStack( string check ) => ChildProcess.Run( nameof( DeepTreeTests ), check );

    // An error reaches the caller as the same exception

    private static void ThrowBelowADeepTree()
    {
        var invalid = TryCatch( One, Catch( typeof( Exception ), One, Await( Constant( Task.FromResult( true ) ) ) ) );
        var block = BlockAsync( Nest( invalid, tree => Add( tree, One ) ) );

        var exception = Assert.ThrowsExactly<InvalidOperationException>( () => block.Reduce() );

        Assert.Contains( nameof( AsyncBlockExpression ), exception.Message );
    }

    // A nested block is still built by the compiler that is in use

    private static void ReduceWithoutFlow()
    {
        var builder = new CountingBuilder();
        var nested = Await( BlockAsync( Wait(), One ) );
        var block = BlockAsync( Nest( nested, tree => Add( tree, One ) ) );

        using ( ExecutionContext.SuppressFlow() )
        using ( CoroutineBuilderContext.SetScope( builder ) )
            block.Reduce();

        Assert.AreEqual( 2, builder.Count );
    }

    private sealed class CountingBuilder : ICoroutineDelegateBuilder
    {
        public int Count { get; private set; }

        public Delegate Create( LambdaExpression lambda )
        {
            Count++;
            return lambda.Compile();
        }
    }

    internal static void RunInChild( string[] arguments )
    {
        Action check = arguments[0] switch
        {
            nameof( ThrowBelowADeepTree ) => ThrowBelowADeepTree,
            nameof( ReduceWithoutFlow ) => ReduceWithoutFlow,
            _ => () => CompileInEveryPlace( arguments )
        };

        // A stack of a known size. An exception here ends the process with an error.

        var thread = new Thread( () => check(), StackSize );
        thread.Start();
        thread.Join();
    }

    private static void CompileInEveryPlace( string[] arguments )
    {
        var chain = Chains[arguments[0]];
        var compiler = Enum.Parse<CompilerType>( arguments[1] );
        var expected = Expected( arguments[0] );

        // The blocks are there for the way each level is visited, which one place shows

        var places = arguments[0].StartsWith( "block" ) ? Places.Take( 1 ) : Places;

        foreach ( var (place, create) in places )
        {
            Console.WriteLine( place ); // the last one is where it stopped

            var run = Compile( create( chain ), compiler );

            if ( SlowToRun.Contains( arguments[0] ) )
                continue;

            var actual = 0;

            // The JIT needs a stack too when the method first runs, and that is not what this tests

            var thread = new Thread( () => actual = run(), RunStackSize );
            thread.Start();
            thread.Join();

            if ( actual != expected )
                throw new InvalidOperationException( $"{place}: expected {expected}, but was {actual}." );
        }
    }

    private static int Expected( string chain ) => chain switch
    {
        "add" or "add on the right" or "concat" => Depth + 1,
        "fluent call" => Depth,
        _ => 1
    };

    private static Func<int> Compile( LambdaExpression lambda, CompilerType compiler )
    {
        switch ( lambda )
        {
            case Expression<Func<Task<int>>> task:
                var start = task.Compile( compiler );
                return () => start().GetAwaiter().GetResult();

            case Expression<Func<IEnumerable<int>>> items:
                var create = items.Compile( compiler );
                return () => create().Last();

            default:
                throw new ArgumentException( lambda.Type.Name );
        }
    }

    private static Expression Nest( Expression start, Func<Expression, Expression> step )
    {
        for ( var level = 0; level < Depth; level++ )
            start = step( start );

        return start;
    }

    private static Expression BlockOf( int count, Expression last ) => Block( [.. Enumerable.Repeat( One, count - 1 ), last] );

    private static Expression IsOne( Expression value ) => Equal( value, One );

    private static Expression ToInt( Expression value ) => Condition( value, One, Constant( 0 ) );

    private static Expression Concat( Expression left ) =>
        Add( left, Constant( "a" ), typeof( string ).GetMethod( "Concat", [typeof( string ), typeof( string )] ) );

    private static Expression Append( Expression builder ) =>
        Call( builder, typeof( StringBuilder ).GetMethod( "Append", [typeof( string )] )!, Constant( "a" ) );

    private static Expression Slice( Expression span ) =>
        Call( span, typeof( ReadOnlySpan<int> ).GetMethod( "Slice", [typeof( int )] )!, Constant( 0 ) );

    private static AwaitExpression Wait() => Await( Call( typeof( Task ), nameof( Task.Delay ), null, One ) );

    private static LambdaExpression Async( Expression body ) => Lambda<Func<Task<int>>>( body );
}
