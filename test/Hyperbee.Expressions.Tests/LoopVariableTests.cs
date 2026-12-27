using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;
using static Hyperbee.Expressions.Lab.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// What a loop variable is to the code that keeps it, and to a variable around the loop that
/// is the same object.
/// </summary>
/// <remarks>
/// As in C#, each pass of a <c>foreach</c> has a variable of its own, and all the passes of a
/// <c>for</c> share one.
/// </remarks>
[TestClass]
public class LoopVariableTests
{
    // Every case builds a new tree, because a coroutine block keeps what it reduced to

    private static readonly Dictionary<string, (Func<Expression> Build, string Expected)> Cases = new()
    {
        // Each pass of a foreach has its own variable

        ["foreach, lambda"] = (() => Collect( ( x, list ) => ForEach( Numbers, x, Keep( list, x ) ) ), "1,2,3"),

        ["foreach, lambda writes"] = (() => Collect( ( x, list ) => ForEach( Numbers, x, Keep( list, AddAssign( x, Constant( 10 ) ) ) ) ), "11,12,13"),

        ["foreach, body writes after the lambda is made"] = (() => Collect( ( x, list ) => ForEach( Numbers, x, Block(
            Keep( list, x ),
            MultiplyAssign( x, Constant( 10 ) ) ) ) ), "10,20,30"),

        ["foreach, continue and break"] = (() => Collect( ( x, list ) => ForEach( Numbers, x, ( breakLabel, continueLabel ) => Block(
            IfThen( Equal( x, Constant( 1 ) ), Continue( continueLabel ) ),
            Keep( list, x ),
            IfThen( Equal( x, Constant( 2 ) ), Break( breakLabel ) ) ) ) ), "2"),

        ["foreach, nested loops"] = (() => Collect( ( x, list ) =>
        {
            var y = Int( "y" );
            return ForEach( Numbers, x, ForEach( Numbers, y, Keep( list, Add( Multiply( x, Constant( 10 ) ), y ) ) ) );
        } ), "11,12,13,21,22,23,31,32,33"),

        ["foreach, nested loops with one variable object"] = (() => Collect( ( x, list ) =>
            ForEach( Numbers, x, Block( Keep( list, x ), ForEach( Constant( new[] { 7, 8 } ), x, Keep( list, x ) ) ) ) ), "1,7,8,2,7,8,3,7,8"),

        ["foreach, block started in the body"] = (() => CollectTasks( ( x, list ) =>
            ForEach( Numbers, x, AddTask( list, BlockAsync( Pause(), x ) ) ) ), "1,2,3"),

        ["for, lambda"] = (() => Collect( ( x, list ) => CountTo( 3, x, Keep( list, x ) ) ), "3,3,3"),

        // The same when the loop waits

        ["async foreach, lambda"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block( Keep( list, x ), Pause() ) ) ), "1,2,3"),

        ["async foreach, lambda after the wait"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block( Pause(), Keep( list, x ) ) ) ), "1,2,3"),

        ["async foreach, lambda writes"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block( Keep( list, AddAssign( x, Constant( 10 ) ) ), Pause() ) ) ), "11,12,13"),

        ["async foreach, body writes after the lambda is made"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block( Keep( list, x ), Pause(), MultiplyAssign( x, Constant( 10 ) ) ) ) ), "10,20,30"),

        ["async foreach, body waits for the variable"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block( Keep( list, x ), Assign( x, Add( Await( Echo( x ) ), Constant( 5 ) ) ) ) ) ), "6,7,8"),

        // So does a variable that is declared in the body of any loop

        ["async foreach, lambda keeps a variable of the body"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, KeepLocal( list, x ) ) ), "1,2,3"),

        ["async for, lambda keeps a variable of the body"] = (() => CollectAsync( ( x, list ) =>
            CountTo( 3, x, KeepLocal( list, x ) ) ), "0,1,2"),

        ["async while, lambda keeps a variable of the body"] = (() => CollectAsync( ( x, list ) => Block( [x],
            Assign( x, Constant( 0 ) ),
            While( LessThan( PreIncrementAssign( x ), Constant( 4 ) ), KeepLocal( list, x ) ) ) ), "1,2,3"),

        ["async loop, lambda keeps a variable of the body"] = (() => CollectAsync( ( x, list ) =>
        {
            var end = Label();
            return Block( [x],
                Assign( x, Constant( 0 ) ),
                Loop( Block( IfThen( GreaterThan( PreIncrementAssign( x ), Constant( 3 ) ), Break( end ) ), KeepLocal( list, x ) ), end ) );
        } ), "1,2,3"),

        ["async foreach, continue and break"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, ( breakLabel, continueLabel ) => Block(
                Pause(),
                IfThen( Equal( x, Constant( 1 ) ), Continue( continueLabel ) ),
                Keep( list, x ),
                IfThen( Equal( x, Constant( 2 ) ), Break( breakLabel ) ) ) ) ), "2"),

        ["async foreach, nested loops"] = (() => CollectAsync( ( x, list ) =>
        {
            var y = Int( "y" );
            return ForEach( Numbers, x, ForEach( Numbers, y, Block( Pause(), Keep( list, Add( Multiply( x, Constant( 10 ) ), y ) ) ) ) );
        } ), "11,12,13,21,22,23,31,32,33"),

        ["async foreach, nested loops with one variable object"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block(
                Keep( list, x ),
                ForEach( Constant( new[] { 7, 8 } ), x, Block( Pause(), Keep( list, x ) ) ) ) ) ), "1,7,8,2,7,8,3,7,8"),

        ["async foreach, variable declared again in the body"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block(
                Pause(),
                Keep( list, x ),
                Block( [x], Assign( x, Constant( 9 ) ), Pause(), Keep( list, x ) ) ) ) ), "1,9,2,9,3,9"),

        ["async foreach, lambda in a lambda"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block( Keep( list, Invoke( Lambda<Func<int>>( x ) ) ), Pause() ) ) ), "1,2,3"),

        ["async foreach, quoted lambda"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block( Append( list, Call( typeof( LoopVariableTests ), nameof( CompileQuoted ), null, Quote( Lambda<Func<int>>( x ) ) ) ), Pause() ) ) ), "1,2,3"),

        ["async foreach, lambda parameter hides the variable"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block( Pause(), Keep( list, Add( x, Invoke( Lambda<Func<int, int>>( x, x ), Constant( 10 ) ) ) ) ) ) ), "11,12,13"),

        ["async foreach, runtime variables"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block( Append( list, Call( typeof( LoopVariableTests ), nameof( ReadFirst ), null, RuntimeVariables( x ) ) ), Pause() ) ) ), "1,2,3"),

        ["async foreach, block started in the body"] = (() => CollectTasksAsync( ( x, list ) =>
            ForEach( Numbers, x, Block( AddTask( list, BlockAsync( Pause(), x ) ), Pause( 0 ) ) ) ), "1,2,3"),

        ["async foreach, enumerable made in the body"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block(
                Append( list, Call( typeof( LoopVariableTests ), nameof( FirstLater ), null, BlockEnumerable( YieldReturn( x ) ) ) ),
                Pause() ) ) ), "1,2,3"),

        ["async foreach, in a try"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, TryCatchFinally(
                Block( typeof( void ), Pause(), Throw( New( typeof( InvalidOperationException ) ) ) ),
                Pause( 0 ),
                Catch( typeof( InvalidOperationException ), Keep( list, x ) ) ) ) ), "1,2,3"),

        ["async foreach, variable not kept"] = (() => CollectAsync( ( x, list ) =>
        {
            var sum = Int( "sum" );
            return Block( [sum], ForEach( Numbers, x, AddAssign( sum, Await( Echo( x ) ) ) ), Keep( list, sum ) );
        } ), "6"),

        ["async foreach, member of a struct written"] = (() => CollectAsync( ( _, list ) =>
        {
            var pair = Variable( typeof( (int, int) ), "pair" );
            var first = Field( pair, "Item1" );
            return ForEach( Constant( new[] { (1, 0), (2, 0) } ), pair, Block(
                Keep( list, first ),
                Assign( first, Add( first, Constant( 10 ) ) ),
                Pause() ) );
        } ), "11,12"),

        ["async foreach, conversion reads the variable"] = (() => CollectAsync( ( x, list ) =>
            ForEach( Numbers, x, Block(
                Keep( list, x ),
                Assign( x, Coalesce( Constant( "a" ), Constant( 0 ), Lambda<Func<string, int>>( Multiply( x, Constant( 10 ) ), Parameter( typeof( string ) ) ) ) ),
                Pause() ) ) ), "10,20,30"),

        ["async for, lambda"] = (() => CollectAsync( ( x, list ) => CountTo( 3, x, Block( Keep( list, x ), Pause() ) ) ), "3,3,3"),

        ["enumerable foreach, lambda"] = (() =>
        {
            var x = Int( "x" );
            return BlockEnumerable( ForEach( Numbers, x, YieldReturn( Lambda<Func<int>>( x ) ) ) );
        }, "1,2,3"),

        ["enumerable foreach, lambda keeps a variable of the body"] = (() =>
        {
            var (x, y) = (Int( "x" ), Int( "y" ));
            return BlockEnumerable( ForEach( Numbers, x, Block( [y], Assign( y, x ), YieldReturn( Lambda<Func<int>>( y ) ) ) ) );
        }, "1,2,3"),

        ["map, lambda"] = (() => Collect( ( _, list ) =>
            Map( Numbers, item => Block( Keep( list, item ), item ) ) ), "1,2,3"),

        ["map, lambda reads the index"] = (() => Collect( ( _, list ) =>
            Map( Numbers, ( item, index ) => Block( Keep( list, Add( item, index ) ), item ) ) ), "4,5,6"),

        ["reduce, lambda"] = (() => Collect( ( _, list ) =>
            Reduce( Numbers, Constant( 0 ), ( sum, item ) => Block( Keep( list, item ), Add( sum, item ) ) ) ), "1,2,3"),

        ["reduce, lambda reads the sum and the index"] = (() => Collect( ( _, list ) =>
            Reduce( Numbers, Constant( 0 ), ( sum, item, index ) => Block( Keep( list, Add( Add( sum, index ), item ) ), Add( sum, item ) ) ) ), "10,11,12"),

        ["async, does not wait: map, lambda"] = (() => CollectAsync( ( _, list ) =>
            Map( Numbers, item => Block( Keep( list, item ), item ) ) ), "1,2,3"),

        ["async, does not wait: map, lambda reads the index"] = (() => CollectAsync( ( _, list ) =>
            Map( Numbers, ( item, index ) => Block( Keep( list, Add( item, index ) ), item ) ) ), "4,5,6"),

        ["async, does not wait: reduce, lambda"] = (() => CollectAsync( ( _, list ) =>
            Reduce( Numbers, Constant( 0 ), ( sum, item ) => Block( Keep( list, item ), Add( sum, item ) ) ) ), "1,2,3"),

        ["async, does not wait: reduce, lambda reads the sum and the index"] = (() => CollectAsync( ( _, list ) =>
            Reduce( Numbers, Constant( 0 ), ( sum, item, index ) => Block( Keep( list, Add( Add( sum, index ), item ) ), Add( sum, item ) ) ) ), "10,11,12"),

        ["async map, lambda"] = (() => CollectAsync( ( _, list ) =>
            Map( Numbers, item => Block( Pause(), Keep( list, item ), item ) ) ), "1,2,3"),

        ["async map, lambda reads the index"] = (() => CollectAsync( ( _, list ) =>
            Map( Numbers, ( item, index ) => Block( Pause(), Keep( list, Add( item, index ) ), item ) ) ), "4,5,6"),

        ["async reduce, lambda"] = (() => CollectAsync( ( _, list ) =>
            Reduce( Numbers, Constant( 0 ), ( sum, item ) => Block( Pause(), Keep( list, item ), Add( sum, item ) ) ) ), "1,2,3"),

        ["async reduce, lambda reads the sum and the index"] = (() => CollectAsync( ( _, list ) =>
            Reduce( Numbers, Constant( 0 ), ( sum, item, index ) => Block( Pause(), Keep( list, Add( Add( sum, index ), item ) ), Add( sum, item ) ) ) ), "10,11,12"),

        ["async for, lambda and a parameter that is the same object"] = (() => CollectAsync( ( x, list ) => CountTo( 3, x, Block( Keep( list, x ), Pause(), Invoke( Lambda<Func<int, int>>( AddAssign( x, Constant( 5 ) ), x ), Constant( 1 ) ) ) ) ), "3,3,3"),

        ["async for, lambda and a nested block that declares the same object"] = (() => CollectAsync( ( x, list ) => CountTo( 3, x, Block( Keep( list, x ), Pause(), Await( BlockAsync( [x], Assign( x, Constant( 9 ) ), Pause(), x ) ) ) ) ), "3,3,3"),

        ["async for, lambda and a nested enumerable that declares the same object"] = (() => CollectAsync( ( x, list ) => CountTo( 3, x, Block( Keep( list, x ), Pause(), Call( typeof( Enumerable ), "ToArray", [typeof( int )], BlockEnumerable( [x], Assign( x, Constant( 9 ) ), YieldReturn( x ) ) ) ) ) ), "3,3,3"),

        ["async loop, body assigns a variable in a lambda parameter's place"] = (() => CollectAsync( ( x, list ) => ForEach( Numbers, x, Block(
            [x],
            Pause(),
            Assign( x, Constant( 4 ) ),
            Keep( list, Invoke( Lambda<Func<int, int>>( x, x ), Add( x, Constant( 1 ) ) ) ) ) ) ), "5,5,5"),

        ["async, lambda keeps a caught exception"] = (() => CollectAsync( ( x, list ) =>
        {
            var error = Variable( typeof( ArgumentException ), "error" );
            return ForEach( Numbers, x, TryCatch(
                Block( Pause(), Throw( New( typeof( ArgumentException ).GetConstructor( [typeof( string )] )!, Call( x, "ToString", null ) ) ) ),
                Catch( error, Block( Pause(), Keep( list, Call( typeof( int ), "Parse", null, Property( error, "Message" ) ) ) ) ) ) );
        } ), "1,2,3"),

        ["async, lambda keeps a filtered exception"] = (() => CollectAsync( ( x, list ) =>
        {
            var error = Variable( typeof( ArgumentException ), "error" );
            return ForEach( Numbers, x, TryCatch(
                Block( Pause(), Throw( New( typeof( ArgumentException ).GetConstructor( [typeof( string )] )!, Call( x, "ToString", null ) ) ) ),
                Catch( error,
                    Keep( list, Call( typeof( int ), "Parse", null, Property( error, "Message" ) ) ),
                    NotEqual( Property( error, "Message" ), Constant( "" ) ) ) ) );
        } ), "1,2,3"),

        // A loop in a block may use a variable object that is also declared around the block

        ["for reuses a variable around the block"] = (() => Around( i => CountTo( 3, i, Pause() ) ), "5"),
        ["for that does not wait reuses a variable around the block"] = (() => Around( i => CountTo( 3, i, Empty() ) ), "5"),
        ["foreach reuses a variable around the block"] = (() => Around( i => ForEach( Numbers, i, Pause() ) ), "5"),
        ["using reuses a variable around the block"] = (() =>
        {
            var stream = Variable( typeof( MemoryStream ), "stream" );
            return Block( [stream],
                Assign( stream, New( typeof( MemoryStream ) ) ),
                Property( BlockAsync(
                    Using( stream, New( typeof( MemoryStream ) ), Pause() ),
                    Condition( Property( stream, nameof( Stream.CanRead ) ), Constant( 1 ), Constant( 0 ) ) ), "Result" ) );
        }, "1"),

        ["for reuses a variable that the block reads before and after"] = (() =>
        {
            var (i, s) = (Int( "i" ), Int( "s" ));
            return Block( [i],
                Assign( i, Constant( 5 ) ),
                Property( BlockAsync( [s],
                    Assign( s, i ),
                    CountTo( 3, i, Block( Pause(), AddAssign( s, Multiply( i, Constant( 10 ) ) ) ) ),
                    AddAssign( s, Multiply( i, Constant( 100 ) ) ) ), "Result" ) );
        }, "535"),

        ["for reuses a variable that the block writes after"] = (() =>
        {
            var i = Int( "i" );
            return Block( [i],
                Assign( i, Constant( 5 ) ),
                WaitFor( BlockAsync( CountTo( 3, i, Pause() ), AddAssign( i, Constant( 2 ) ) ) ),
                i );
        }, "7"),

        ["for reuses a parameter of the lambda"] = (() =>
        {
            var i = Int( "i" );
            return Invoke( Lambda<Func<int, int>>(
                Add( Property( BlockAsync( [], CountTo( 3, i, Pause() ), i ), "Result" ), i ), i ), Constant( 5 ) );
        }, "10"),

        ["for in a nested block reuses a variable of the outer one"] = (() =>
        {
            var i = Int( "i" );
            return BlockAsync( [i],
                Assign( i, Constant( 5 ) ),
                Await( BlockAsync( CountTo( 3, i, Pause() ) ) ),
                i );
        }, "5"),

        ["for that does not wait reuses a variable of its block"] = (() => Inside( i => Block( CountTo( 3, i, Empty() ), Pause() ) ), "5"),
        ["for in a lambda reuses a variable of its block"] = (() => Inside( i => Block( Invoke( Lambda<Action>( CountTo( 3, i, Empty() ) ) ), Pause() ) ), "5"),
        ["foreach that does not wait reuses a variable of its block"] = (() => InsideSum( ( i, s ) => Block( ForEach( Numbers, i, AddAssign( s, i ) ), Pause() ) ), "65"),
        ["foreach in a lambda reuses a variable of its block"] = (() => InsideSum( ( i, s ) => Block( Invoke( Lambda<Action>( ForEach( Numbers, i, AddAssign( s, i ) ) ) ), Pause() ) ), "65"),
        ["foreach in a nested block reuses a variable of the outer one"] = (() => InsideSum( ( i, s ) => Await( BlockAsync( ForEach( Numbers, i, AddAssign( s, i ) ), Pause() ) ) ), "65"),
        ["foreach that waits in a nested block reuses a variable of the outer one"] = (() => InsideSum( ( i, s ) => Await( BlockAsync( ForEach( Numbers, i, Block( Pause(), AddAssign( s, i ) ) ) ) ) ), "65"),

        ["for in a block, read by a block in its body"] = (() => CollectTasksAsync( ( x, list ) =>
            CountTo( 3, x, Block( AddTask( list, BlockAsync( x ) ), Pause() ) ) ), "0,1,2"),

        ["for reuses a variable around an enumerable"] = (() =>
        {
            var i = Int( "i" );
            return Block( [i],
                Assign( i, Constant( 5 ) ),
                Call( typeof( Enumerable ), nameof( Enumerable.ToArray ), [typeof( int )],
                    BlockEnumerable( CountTo( 3, i, YieldReturn( i ) ), YieldReturn( i ) ) ) );
        }, "0,1,2,5")
    };

    // What the other compilers get wrong with or without a loop

    private const string FecCopies = "FEC copies a captured variable into the lambda, so a later write is not seen.";
    private const string FecConversion = "FEC ignores the conversion of a Coalesce.";
    private const string HecQuote = "Hyperbee.Expressions.Compiler 1.7.10 does not share a variable with a quoted lambda.";
    private const string HecConversion = "Hyperbee.Expressions.Compiler 1.7.10 does not share a variable with the conversion of a Coalesce.";

    private static readonly Dictionary<(string Name, CompilerType Compiler), string> Gaps = new()
    {
        [("for, lambda", CompilerType.Fast)] = FecCopies,
        [("foreach, nested loops with one variable object", CompilerType.Fast)] = FecCopies,
        [("async, does not wait: map, lambda reads the index", CompilerType.Fast)] = FecCopies,
        [("async, does not wait: reduce, lambda reads the sum and the index", CompilerType.Fast)] = FecCopies,
        [("async foreach, conversion reads the variable", CompilerType.Fast)] = FecConversion,
        [("async foreach, conversion reads the variable", CompilerType.Hyperbee)] = HecConversion,
        [("async foreach, quoted lambda", CompilerType.Hyperbee)] = HecQuote
    };

    public static IEnumerable<object[]> Data =>
        from name in Cases.Keys
        from compiler in Enum.GetValues<CompilerType>()
        select new object[] { name, compiler };

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public async Task LoopVariable( string name, CompilerType compiler )
    {
        if ( Gaps.TryGetValue( (name, compiler), out var gap ) )
            Assert.Inconclusive( gap );

        var (build, expected) = Cases[name];

        var run = Lambda<Func<object>>( Convert( build(), typeof( object ) ) ).Compile( compiler );

        Assert.AreEqual( expected, await Show( run() ) );
    }

    private static async Task<string> Show( object value )
    {
        return value switch
        {
            Task<List<Func<int>>> task => await Show( await task ),
            Task<List<Task<int>>> task => await Show( await task ),
            Task<int> task => (await task).ToString(),
            IEnumerable<Func<int>> functions => string.Join( ",", functions.ToArray().Select( function => function() ) ),
            IEnumerable<Task<int>> tasks => string.Join( ",", await Task.WhenAll( tasks ) ),
            IEnumerable<int> items => string.Join( ",", items ),
            _ => value.ToString()
        };
    }

    // Helpers that the trees call

    public static async Task<int> EchoAsync( int value )
    {
        await Task.Yield();
        return value;
    }

    public static Func<int> CompileQuoted( Expression<Func<int>> expression ) => expression.Compile();

    public static Func<int> ReadFirst( IRuntimeVariables variables ) => () => (int) variables[0];

    public static Func<int> FirstLater( IEnumerable<int> items ) => items.First;

    // Parts of the trees

    private static Expression Numbers => Constant( new List<int> { 1, 2, 3 } );

    private static ParameterExpression Int( string name ) => Variable( typeof( int ), name );

    private static Expression Pause( int milliseconds = 1 ) => Await( Call( typeof( Task ), nameof( Task.Delay ), null, Constant( milliseconds ) ) );

    private static Expression Echo( Expression value ) => Call( typeof( LoopVariableTests ), nameof( EchoAsync ), null, value );

    private static Expression WaitFor( Expression task ) => Call( task, typeof( Task ).GetMethod( nameof( Task.Wait ), Type.EmptyTypes )! );

    private static Expression Append( ParameterExpression list, Expression item ) => Call( list, "Add", null, item );

    private static Expression Keep( ParameterExpression list, Expression body ) => Append( list, Lambda<Func<int>>( body ) );

    private static Expression KeepLocal( ParameterExpression list, Expression value )
    {
        var local = Int( "local" );
        return Block( [local], Pause(), Assign( local, value ), Keep( list, local ), Pause() );
    }

    private static Expression AddTask( ParameterExpression list, Expression task ) => Append( list, task );

    private static ForExpression CountTo( int limit, ParameterExpression index, Expression body ) =>
        For( [index], Assign( index, Constant( 0 ) ), LessThan( index, Constant( limit ) ), PostIncrementAssign( index ), body );

    private static Expression Around( Func<ParameterExpression, Expression> loop )
    {
        var i = Int( "i" );
        return Block( [i], Assign( i, Constant( 5 ) ), WaitFor( BlockAsync( loop( i ) ) ), i );
    }

    private static Expression Inside( Func<ParameterExpression, Expression> loop )
    {
        var i = Int( "i" );
        return BlockAsync( [i], Assign( i, Constant( 5 ) ), loop( i ), i );
    }

    private static Expression InsideSum( Func<ParameterExpression, ParameterExpression, Expression> loop )
    {
        var (i, s) = (Int( "i" ), Int( "s" ));
        return BlockAsync( [i, s], Assign( i, Constant( 5 ) ), loop( i, s ), Add( Multiply( s, Constant( 10 ) ), i ) );
    }

    private static Expression Collect( Func<ParameterExpression, ParameterExpression, Expression> loop ) => Fill( typeof( List<Func<int>> ), loop, Block );

    private static Expression CollectTasks( Func<ParameterExpression, ParameterExpression, Expression> loop ) => Fill( typeof( List<Task<int>> ), loop, Block );

    private static Expression CollectAsync( Func<ParameterExpression, ParameterExpression, Expression> loop ) => Fill( typeof( List<Func<int>> ), loop, BlockAsync );

    private static Expression CollectTasksAsync( Func<ParameterExpression, ParameterExpression, Expression> loop ) => Fill( typeof( List<Task<int>> ), loop, BlockAsync );

    private static Expression Fill( Type type, Func<ParameterExpression, ParameterExpression, Expression> loop, Func<ParameterExpression[], Expression[], Expression> block )
    {
        var list = Variable( type, "list" );
        return block( [list], [Assign( list, New( type ) ), loop( Int( "x" ), list ), list] );
    }
}
