using System.Linq.Expressions;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// Async blocks that end without a value, after an await that gives one. The awaited value
/// must not become the result of the block, which has none.
/// </summary>
[TestClass]
public class BlockAsyncVoidEndingTests
{
    private static readonly ParameterExpression X = Variable( typeof( int ), "x" );

    private readonly List<string> _log = [];

    private static readonly CompilerType[] AllCompilers =
        [CompilerType.Fast, CompilerType.System, CompilerType.Interpret, CompilerType.Hyperbee];

    // Each ending logs "end" once

    private static readonly Dictionary<string, Func<Expression, Expression>> Endings = new()
    {
        ["call"] = log => log,
        ["call, then empty"] = log => Block( log, Empty() ),
        ["block"] = log => Block( typeof( void ), log, Constant( 5 ) ),
        ["if"] = log => IfThen( Equal( X, Constant( 1 ) ), log ),
        ["if, else"] = log => IfThenElse( Equal( X, Constant( 2 ) ), Empty(), log ),
        ["if, branches of different types"] = log =>
            Condition( Equal( X, Constant( 1 ) ), Block( log, Constant( "text" ) ), Constant( 5 ), typeof( void ) ),
        ["switch"] = log => Switch( typeof( void ), X, null, null, SwitchCase( log, Constant( 1 ) ) ),
        ["switch, default"] = log => Switch( typeof( void ), X, log, null, SwitchCase( Empty(), Constant( 2 ) ) ),
        ["try, catch"] = log => TryCatch( log, Catch( typeof( Exception ), Empty() ) ),
        ["try, branches of different types"] = log =>
            MakeTry( typeof( void ), Block( log, Constant( "text" ) ), null, null, [Catch( typeof( Exception ), Constant( 5 ) )] ),
        ["try, finally"] = log => TryFinally( Empty(), log ),
        ["loop"] = log =>
        {
            var done = Label( "done" );
            return Loop( Block( log, Break( done ) ), done );
        },
        ["do"] = log =>
        {
            var done = Label( "done" );
            return Loop( Block( log, IfThen( Equal( X, Constant( 1 ) ), Break( done ) ) ), done );
        },
        ["while"] = log => While( Equal( X, Constant( 1 ) ), Block( log, Assign( X, Constant( 2 ) ) ) ),
        ["for"] = log =>
        {
            var i = Variable( typeof( int ), "i" );
            return For( [i], Assign( i, Constant( 0 ) ), LessThan( i, Constant( 1 ) ), PreIncrementAssign( i ), log );
        },
        ["foreach"] = log => ForEach( Constant( new[] { 1 } ), Variable( typeof( int ), "item" ), log ),
        ["using"] = log => Using( New( typeof( MemoryStream ) ), log ),
        ["return"] = log =>
        {
            var end = Label( "end" );
            return Block( log, Return( end ), Label( end ) );
        }
    };

    public static IEnumerable<object[]> EndingCases =>
        from ending in Endings.Keys
        from compiler in AllCompilers
        from completer in new[] { CompleterType.Immediate, CompleterType.Deferred }
        from optimize in new[] { true, false }
        select new object[] { ending, compiler, completer, optimize };

    [TestMethod]
    [DynamicData( nameof( EndingCases ) )]
    public Task Block_ShouldEndWithoutAValue( string ending, CompilerType compiler, CompleterType completer, bool optimize )
    {
        return Verify( compiler, [X], [
            Assign( X, AwaitValue( Constant( 1 ), completer ) ),
            Endings[ending]( Log( "end" ) )
        ], optimize, "end" );
    }

    public static IEnumerable<object[]> ValueCases =>
        from value in new object[] { 1, "text", 1.5m, DayOfWeek.Friday, new[] { 1 } }
        from compiler in AllCompilers
        from completer in new[] { CompleterType.Immediate, CompleterType.Deferred }
        select new[] { value, compiler, completer };

    [TestMethod]
    [DynamicData( nameof( ValueCases ) )]
    public Task Block_ShouldDropTheAwaitedValue( object value, CompilerType compiler, CompleterType completer )
    {
        return Verify( compiler, [], [AwaitValue( Constant( value ), completer ), Log( "end" )], true, "end" );
    }

    [TestMethod]
    [DynamicData( nameof( ValueCases ) )]
    public Task Block_ShouldDropTheAwaitedObject( object value, CompilerType compiler, CompleterType completer )
    {
        // The type of the value says nothing here: an object could be anything

        return Verify( compiler, [], [AwaitValue( Constant( value, typeof( object ) ), completer ), Log( "end" )], true, "end" );
    }

    public static IEnumerable<object[]> StatementCases =>
        from statement in new[] { "operand", "argument", "null", "statement between", "two awaits", "typed if", "typed try", "typed block" }
        from compiler in AllCompilers
        from completer in new[] { CompleterType.Immediate, CompleterType.Deferred }
        select new object[] { statement, compiler, completer };

    [TestMethod]
    [DynamicData( nameof( StatementCases ) )]
    public Task Block_ShouldEndWithoutAValue_AfterAStatementThatAwaits( string statement, CompilerType compiler, CompleterType completer )
    {
        var value = AwaitValue( Constant( 1 ), completer );

        Expression awaits = statement switch
        {
            "operand" => Assign( X, Add( value, Constant( 1 ) ) ),
            "argument" => Call( typeof( Math ), nameof( Math.Abs ), null, value ),
            "null" => AwaitValue( Constant( null, typeof( string ) ), completer ),
            "statement between" => Block( Assign( X, value ), Assign( X, Constant( 5 ) ) ),
            "two awaits" => Add( value, AwaitValue( Constant( 2 ), completer ) ),
            "typed if" => Condition( Equal( X, Constant( 0 ) ), value, Constant( 2 ) ),
            "typed try" => TryCatch( value, Catch( typeof( Exception ), Constant( 2 ) ) ),
            "typed block" => Block( value, Constant( 2 ) ),
            _ => throw new ArgumentOutOfRangeException( nameof( statement ) )
        };

        return Verify( compiler, [X], [awaits, Log( "end" )], true, "end" );
    }

    public static IEnumerable<object[]> Compilers =>
        from compiler in AllCompilers
        select new object[] { compiler };

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Block_ShouldEndWithoutAValue_AfterAnAwaitWithoutOne( CompilerType compiler )
    {
        return Verify( compiler, [], [
            AwaitValue( Constant( 1 ), CompleterType.Deferred ),
            Await( AsyncHelper.Completer( Constant( CompleterType.Deferred ) ) ),
            Log( "end" )
        ], true, "end" );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Block_ShouldEndWithoutAValue_InAnotherBlock( CompilerType compiler )
    {
        var inner = BlockAsync( AwaitValue( Constant( 1 ), CompleterType.Deferred ), Log( "inner" ) );

        return Verify( compiler, [], [Await( inner ), AwaitValue( Constant( "text" ), CompleterType.Deferred ), Log( "end" )], true, "inner", "end" );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Block_ShouldFault_WhenItsEndThrows( CompilerType compiler )
    {
        // The exception is the one of the block, not one about the awaited value

        var block = BlockAsync(
            AwaitValue( Constant( 1 ), CompleterType.Deferred ),
            Throw( New( typeof( InvalidOperationException ).GetConstructor( [typeof( string )] )!, Constant( "failed" ) ) ) );

        var run = Lambda<Func<Task>>( block ).Compile( compiler );

        var ex = await Assert.ThrowsExactlyAsync<InvalidOperationException>( run );
        Assert.AreEqual( "failed", ex.Message );
    }

    // helpers

    private async Task Verify( CompilerType compiler, ParameterExpression[] variables, Expression[] expressions, bool optimize, params string[] log )
    {
        var block = BlockAsync( variables, expressions, new ExpressionRuntimeOptions { Optimize = optimize } );

        Assert.AreEqual( typeof( Task ), block.Type );

        var run = Lambda<Func<Task>>( block ).Compile( compiler );

        for ( var i = 0; i < 2; i++ ) // a block starts fresh on each run
        {
            _log.Clear();
            await run();
            CollectionAssert.AreEqual( log, _log );
        }
    }

    private static Expression AwaitValue( Expression value, CompleterType completer ) =>
        Await( AsyncHelper.Completer( Constant( completer ), value ) );

    private MethodCallExpression Log( string text ) =>
        Call( Constant( _log ), nameof( List<string>.Add ), null, Constant( text ) );
}
