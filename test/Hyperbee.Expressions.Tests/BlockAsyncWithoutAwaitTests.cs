using System.Linq.Expressions;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// Async blocks with nothing to await. As in C#, the block runs to its end when it starts,
/// and its result or exception is in the task.
/// </summary>
[TestClass]
public class BlockAsyncWithoutAwaitTests
{
    private readonly List<string> _log = [];

    public static IEnumerable<object[]> Compilers =>
        from compiler in new[] { CompilerType.Fast, CompilerType.System, CompilerType.Interpret, CompilerType.Hyperbee }
        from optimize in new[] { true, false }
        from emit in new[] { true, false }
        select new object[] { compiler, new ExpressionRuntimeOptions { Optimize = optimize, EmitMoveNextIntoType = emit } };

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Block_ShouldReturnTheLastValue( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        return Verify( compiler, 7, Async( [Constant( 7 )], options ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Block_ShouldRun_WithoutAValue( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        var task = Lambda<Func<Task>>( Async( [Log( "ran" ), Empty()], options ) ).Compile( compiler )();

        Assert.IsTrue( task.IsCompletedSuccessfully );
        await task;
        CollectionAssert.AreEqual( new[] { "ran" }, _log );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Block_ShouldReturnAReferenceType( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        return Verify( compiler, "text", Async( [Constant( "text" )], options ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Block_ShouldUseItsVariables( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        var x = Variable( typeof( int ), "x" );

        return Verify( compiler, 6, Async( [x], [Assign( x, Constant( 5 ) ), PreIncrementAssign( x ), x], options ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Block_ShouldReadAndWriteAnEnclosingVariable( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        var x = Variable( typeof( int ), "x" );
        var y = Parameter( typeof( int ), "y" );
        var task = Variable( typeof( Task<int> ), "task" );

        var lambda = Lambda<Func<int, Task<int>>>(
            Block( [x, task],
                Assign( x, y ),
                Assign( task, Async( [AddAssign( x, Constant( 1 ) ), Multiply( x, y )], options ) ),
                task ),
            y );

        var run = compiler == CompilerType.Interpret ? lambda.Compile( true ) : lambda.Compile( compiler );

        Assert.AreEqual( 12, await run( 3 ) );
        Assert.AreEqual( 20, await run( 4 ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Return_ShouldEndTheBlock( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        var end = Label( typeof( int ), "end" );

        return Verify( compiler, 7, Async( [
            IfThen( Constant( true ), Return( end, Constant( 7 ) ) ),
            Log( "skipped" ),
            Label( end, Constant( 0 ) )
        ], options ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Return_ShouldRunFinally( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        var end = Label( typeof( int ), "end" );

        await Verify( compiler, 7, Async( [
            TryFinally( Return( end, Constant( 7 ) ), Log( "finally" ) ),
            Log( "skipped" ),
            Label( end, Constant( 0 ) )
        ], options ), "finally" );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Conditional_ShouldReturnItsValue( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        return Verify( compiler, 1, Async( [Condition( Constant( true ), Constant( 1 ), Constant( 2 ) )], options ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Loop_ShouldRunToItsEnd( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        var x = Variable( typeof( int ), "x" );
        var done = Label( typeof( int ), "done" );

        return Verify( compiler, 3, Async( [x], [
            Assign( x, Constant( 0 ) ),
            Loop( IfThenElse( LessThan( x, Constant( 3 ) ), PreIncrementAssign( x ), Break( done, x ) ), done )
        ], options ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task TryCatch_ShouldReturnItsValue( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        return Verify( compiler, 1, Async( [
            TryCatch( Constant( 1 ), Catch( typeof( InvalidOperationException ), Constant( 2 ) ) )
        ], options ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task TryCatch_ShouldHandleAnException( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        return Verify( compiler, 2, Async( [
            TryCatchFinally(
                Block( Fail( typeof( int ) ) ),
                Log( "finally" ),
                Catch( typeof( InvalidOperationException ), Constant( 2 ) ) )
        ], options ), "finally" );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Exception_ShouldFaultTheTask( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        // Starting the block must not throw: the caller sees the exception when it awaits.

        var task = Lambda<Func<Task<int>>>( Async( [Fail( typeof( void ) ), Constant( 1 )], options ) ).Compile( compiler )();

        Assert.IsTrue( task.IsFaulted );

        var ex = await Assert.ThrowsExactlyAsync<InvalidOperationException>( () => task );
        Assert.AreEqual( "failed", ex.Message );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Block_ShouldBeAwaited_ByAnotherBlock( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        return Verify( compiler, 8, Async( [
            Add( Await( Async( [Constant( 7 )], options ) ), Constant( 1 ) )
        ], options ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Block_ShouldReturnATask_WhenItHoldsAnotherBlock( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        // The outer block never awaits the inner one, so its value is the inner task.

        var task = Lambda<Func<Task<Task<int>>>>( Async( [Async( [Constant( 7 )], options )], options ) ).Compile( compiler )();

        Assert.AreEqual( 7, await await task );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Block_ShouldRun_InsideALambda( CompilerType compiler, ExpressionRuntimeOptions options )
    {
        var x = Parameter( typeof( int ), "x" );

        return Verify( compiler, 5, Invoke( Lambda<Func<int, Task<int>>>( Async( [Add( x, Constant( 1 ) )], options ), x ), Constant( 4 ) ) );
    }

    // helpers

    private async Task Verify<T>( CompilerType compiler, T expected, Expression block, params string[] log )
    {
        var run = Lambda<Func<Task<T>>>( block ).Compile( compiler );

        for ( var i = 0; i < 2; i++ ) // a block starts fresh on each run
        {
            _log.Clear();

            var task = run();

            Assert.IsTrue( task.IsCompleted, "The block has nothing to wait for." );
            Assert.AreEqual( expected, await task );
            CollectionAssert.AreEqual( log, _log );
        }
    }

    private static AsyncBlockExpression Async( Expression[] expressions, ExpressionRuntimeOptions options ) =>
        BlockAsync( expressions, options );

    private static AsyncBlockExpression Async( ParameterExpression[] variables, Expression[] expressions, ExpressionRuntimeOptions options ) =>
        BlockAsync( variables, expressions, options );

    private MethodCallExpression Log( string text ) =>
        Call( Constant( _log ), nameof( List<string>.Add ), null, Constant( text ) );

    private static UnaryExpression Fail( Type type ) =>
        Throw( New( typeof( InvalidOperationException ).GetConstructor( [typeof( string )] )!, Constant( "failed" ) ), type );
}
