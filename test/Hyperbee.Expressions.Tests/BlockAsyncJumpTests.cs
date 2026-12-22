using System.Linq.Expressions;
using System.Reflection;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// Jumps in an async block. Lowering splits the block into states, so a jump has to keep the
/// meaning it has in an ordinary block: run each finally it leaves, stop what it skips, and
/// carry its value.
/// </summary>
/// <remarks>
/// Every case also runs as an ordinary block with the awaits removed, to check the expectation.
/// The interpreter runs it, because it agrees with C#. The System compiler skips a finally when
/// a jump out of its try goes backward.
/// </remarks>
[TestClass]
public class BlockAsyncJumpTests
{
    private static readonly MethodInfo AddMethod = typeof( List<string> ).GetMethod( nameof( List<string>.Add ) )!;

    private readonly List<string> _log = [];

    public static IEnumerable<object[]> Compilers =>
        from completer in new[] { CompleterType.Immediate, CompleterType.Deferred }
        from compiler in new[] { CompilerType.Fast, CompilerType.System, CompilerType.Interpret }
        select new object[] { completer, compiler };

    // Out of a try with a finally

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Goto_ShouldRunFinally( CompleterType completer, CompilerType compiler )
    {
        var done = Label( "done" );

        return Verify( completer, compiler, "body finally done = 1", wait => Body(
            TryFinally(
                Block( wait( Constant( 1 ) ), Log( "body" ), Goto( done ), Log( "skipped" ) ),
                Log( "finally" ) ),
            Log( "skipped" ),
            Label( done ),
            Log( "done" ),
            Constant( 1 ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Goto_ShouldRunFinally_WhenTheJumpIsBeforeTheAwait( CompleterType completer, CompilerType compiler )
    {
        var done = Label( "done" );

        return Verify( completer, compiler, "body finally = 1", wait => Body(
            TryFinally(
                Block( Log( "body" ), IfThen( Constant( true ), Goto( done ) ), wait( Constant( 1 ) ), Log( "skipped" ) ),
                Log( "finally" ) ),
            Log( "skipped" ),
            Label( done ),
            Constant( 1 ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Goto_ShouldRunFinally_WhenOnlyTheFinallyAwaits( CompleterType completer, CompilerType compiler )
    {
        var done = Label( "done" );

        return Verify( completer, compiler, "body finally = 1", wait => Body(
            TryFinally(
                Block( Log( "body" ), Goto( done ) ),
                Block( wait( Constant( 1 ) ), Log( "finally" ) ) ),
            Log( "skipped" ),
            Label( done ),
            Constant( 1 ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Goto_ShouldRunEveryFinally_InnermostFirst( CompleterType completer, CompilerType compiler )
    {
        var done = Label( "done" );

        return Verify( completer, compiler, "body inner middle outer = 1", wait => Body(
            TryFinally(
                Block(
                    TryFinally(
                        Block(
                            TryFinally(
                                Block( wait( Constant( 1 ) ), Log( "body" ), Goto( done ) ),
                                Log( "inner" ) ),
                            Log( "skipped" ) ),
                        Block( wait( Constant( 1 ) ), Log( "middle" ) ) ),
                    Log( "skipped" ) ),
                Log( "outer" ) ),
            Log( "skipped" ),
            Label( done ),
            Constant( 1 ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Goto_ShouldRunOnlyTheFinallysItLeaves( CompleterType completer, CompilerType compiler )
    {
        var done = Label( "done" );

        return Verify( completer, compiler, "body inner between outer after = 1", wait => Body(
            TryFinally(
                Block(
                    TryFinally(
                        Block( wait( Constant( 1 ) ), Log( "body" ), Goto( done ) ),
                        Log( "inner" ) ),
                    Log( "skipped" ),
                    Label( done ),
                    Log( "between" ) ),
                Log( "outer" ) ),
            Log( "after" ),
            Constant( 1 ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Goto_ShouldRunFinallyOnce_WhenItStaysInsideTheTry( CompleterType completer, CompilerType compiler )
    {
        var done = Label( "done" );

        return Verify( completer, compiler, "body done finally after = 1", wait => Body(
            TryFinally(
                Block( wait( Constant( 1 ) ), Log( "body" ), Goto( done ), Log( "skipped" ), Label( done ), Log( "done" ) ),
                Log( "finally" ) ),
            Log( "after" ),
            Constant( 1 ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Goto_ShouldRunFinallyEachTime_WhenItJumpsBackward( CompleterType completer, CompilerType compiler )
    {
        var again = Label( "again" );
        var count = Variable( typeof( int ), "count" );

        return Verify( completer, compiler, "body finally body finally body finally after = 3", wait => Body( [count],
            Label( again ),
            TryFinally(
                Block(
                    Assign( count, Add( count, wait( Constant( 1 ) ) ) ),
                    Log( "body" ),
                    IfThen( LessThan( count, Constant( 3 ) ), Goto( again ) ) ),
                Log( "finally" ) ),
            Log( "after" ),
            count ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Goto_ShouldReachTheRightLabel_WhenATryHasSeveralWaysOut( CompleterType completer, CompilerType compiler )
    {
        foreach ( var (choice, expected) in new[] { (1, "finally first second = 1"), (2, "finally second = 1"), (3, "finally after first second = 1") } )
        {
            var (first, second) = (Label( "first" ), Label( "second" ));
            var value = Variable( typeof( int ), "value" );

            _log.Clear();

            await Verify( completer, compiler, expected, wait => Body( [value],
                TryFinally(
                    Block(
                        Assign( value, wait( Constant( choice ) ) ),
                        IfThen( Equal( value, Constant( 1 ) ), Goto( first ) ),
                        IfThen( Equal( value, Constant( 2 ) ), Goto( second ) ) ),
                    Log( "finally" ) ),
                Log( "after" ),
                Label( first ),
                Log( "first" ),
                Label( second ),
                Log( "second" ),
                Constant( 1 ) ) );
        }
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Goto_ShouldRunFinally_WhenItLeavesACatch( CompleterType completer, CompilerType compiler )
    {
        var done = Label( "done" );

        return Verify( completer, compiler, "body catch finally = 1", wait => Body(
            TryCatchFinally(
                Block( typeof( void ), wait( Constant( 1 ) ), Log( "body" ), Throw( New( typeof( InvalidOperationException ) ) ) ),
                Log( "finally" ),
                Catch( typeof( InvalidOperationException ), Block( Log( "catch" ), Goto( done ), Log( "skipped" ) ) ) ),
            Log( "skipped" ),
            Label( done ),
            Constant( 1 ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Goto_ShouldLeaveATry_ThatHasOnlyACatch( CompleterType completer, CompilerType compiler )
    {
        var done = Label( "done" );

        return Verify( completer, compiler, "body = 1", wait => Body(
            TryCatch(
                Block( wait( Constant( 1 ) ), Log( "body" ), Goto( done ) ),
                Catch( typeof( InvalidOperationException ), Log( "skipped" ) ) ),
            Log( "skipped" ),
            Label( done ),
            Constant( 1 ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Goto_ShouldGiveWayToAnException_FromTheFinally( CompleterType completer, CompilerType compiler )
    {
        var done = Label( "done" );

        return Verify( completer, compiler, "body finally caught = 1", wait => Body(
            TryCatch(
                Block(
                    TryFinally(
                        Block( wait( Constant( 1 ) ), Log( "body" ), Goto( done ) ),
                        Block( typeof( void ), Log( "finally" ), Throw( New( typeof( InvalidOperationException ) ) ) ) ),
                    Label( done ),
                    Log( "skipped" ) ),
                Catch( typeof( InvalidOperationException ), Log( "caught" ) ) ),
            Constant( 1 ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Try_ShouldKeepItsValue_WhenAnotherPathJumpsOut( CompleterType completer, CompilerType compiler )
    {
        var done = Label( "done" );
        var value = Variable( typeof( int ), "value" );

        return Verify( completer, compiler, "finally = 5", wait => Body( [value],
            Assign( value,
                TryFinally(
                    Block( IfThen( Constant( false ), Goto( done ) ), wait( Constant( 5 ) ) ),
                    Log( "finally" ) ) ),
            Label( done ),
            value ), compareWithSync: false ); // .NET does not allow a jump out of an expression
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Try_ShouldNotJumpAgain_WhenItRunsNormallyAfterAJump( CompleterType completer, CompilerType compiler )
    {
        var (next, count) = (Label( "next" ), Variable( typeof( int ), "count" ));
        var breakLabel = Label( "break" );

        return Verify( completer, compiler, "finally next finally normal next = 2", wait => Body( [count],
            Loop( Block(
                TryFinally(
                    Block( Assign( count, Add( count, wait( Constant( 1 ) ) ) ), IfThen( Equal( count, Constant( 1 ) ), Goto( next ) ) ),
                    Log( "finally" ) ),
                Log( "normal" ),
                Label( next ),
                Log( "next" ),
                IfThen( Equal( count, Constant( 2 ) ), Break( breakLabel ) ) ), breakLabel ),
            count ) );
    }

    // Break and continue

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task BreakAndContinue_ShouldRunFinally( CompleterType completer, CompilerType compiler )
    {
        var (breakLabel, continueLabel, count) = (Label( "break" ), Label( "continue" ), Variable( typeof( int ), "count" ));

        return Verify( completer, compiler, "finally finally body finally finally after = 4", wait => Body( [count],
            Loop(
                TryFinally(
                    Block(
                        Assign( count, Add( count, wait( Constant( 1 ) ) ) ),
                        IfThen( LessThan( count, Constant( 2 ) ), Continue( continueLabel ) ),
                        IfThen( Equal( count, Constant( 3 ) ), Block( Log( "body" ), Continue( continueLabel ) ) ),
                        IfThen( Equal( count, Constant( 4 ) ), Break( breakLabel ) ) ),
                    Log( "finally" ) ),
                breakLabel, continueLabel ),
            Log( "after" ),
            count ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Break_ShouldCarryItsValue( CompleterType completer, CompilerType compiler )
    {
        var breakLabel = Label( typeof( int ), "break" );

        return Verify( completer, compiler, "body = 7", wait => Body(
            Loop( Block( Log( "body" ), Break( breakLabel, wait( Constant( 7 ) ) ), Log( "skipped" ) ), breakLabel ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Goto_ShouldLeaveALoop_ThatHasNoBreakLabel( CompleterType completer, CompilerType compiler )
    {
        var (done, count) = (Label( "done" ), Variable( typeof( int ), "count" ));

        return Verify( completer, compiler, "done = 3", wait => Body( [count],
            Loop( Block(
                Assign( count, Add( count, wait( Constant( 1 ) ) ) ),
                IfThen( Equal( count, Constant( 3 ) ), Goto( done ) ) ) ),
            Label( done ),
            Log( "done" ),
            count ) );
    }

    // Return

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Return_ShouldSkipTheRest( CompleterType completer, CompilerType compiler )
    {
        var exit = Label( typeof( int ), "return" );

        return Verify( completer, compiler, "body = 7", wait => Body(
            wait( Constant( 1 ) ),
            Log( "body" ),
            IfThen( Constant( true ), Return( exit, Constant( 7 ) ) ),
            Log( "skipped" ),
            Label( exit, Constant( 0 ) ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Return_ShouldSkipTheRest_WhenItsValueIsAwaited( CompleterType completer, CompilerType compiler )
    {
        var exit = Label( typeof( int ), "return" );

        return Verify( completer, compiler, "body = 7", wait => Body(
            Log( "body" ),
            IfThen( Constant( true ), Return( exit, wait( Constant( 7 ) ) ) ),
            Log( "skipped" ),
            wait( Constant( 1 ) ),
            Log( "skipped" ),
            Label( exit, Constant( 0 ) ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Return_ShouldGiveTheLabelsDefault_WhenNothingReturns( CompleterType completer, CompilerType compiler )
    {
        var exit = Label( typeof( int ), "return" );

        return Verify( completer, compiler, "end = 9", wait => Body(
            IfThen( Constant( false ), Return( exit, wait( Constant( 7 ) ) ) ),
            Log( "end" ),
            Label( exit, wait( Constant( 9 ) ) ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Return_ShouldRunEveryFinally_ThenGiveItsValue( CompleterType completer, CompilerType compiler )
    {
        var (exit, value) = (Label( typeof( int ), "return" ), Variable( typeof( int ), "value" ));

        // The value is taken before the finally blocks run, so they cannot change it.
        return Verify( completer, compiler, "inner outer = 7", wait => Body( [value],
            Assign( value, Constant( 7 ) ),
            TryFinally(
                Block(
                    TryFinally(
                        Block( wait( Constant( 1 ) ), Return( exit, value ) ),
                        Block( Assign( value, Constant( 8 ) ), Log( "inner" ) ) ),
                    Log( "skipped" ) ),
                Log( "outer" ) ),
            Log( "skipped" ),
            Label( exit, Constant( 0 ) ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Return_ShouldLeaveALoop_WithItsValue( CompleterType completer, CompilerType compiler )
    {
        var (exit, breakLabel, count) = (Label( typeof( int ), "return" ), Label( "break" ), Variable( typeof( int ), "count" ));

        return Verify( completer, compiler, "= 30", wait => Body( [count],
            Loop( Block(
                Assign( count, Add( count, wait( Constant( 1 ) ) ) ),
                IfThen( Equal( count, Constant( 3 ) ), Return( exit, Multiply( count, Constant( 10 ) ) ) ) ), breakLabel ),
            Log( "skipped" ),
            Label( exit, Constant( 0 ) ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Return_ShouldWork_WithoutAValue( CompleterType completer, CompilerType compiler )
    {
        var exit = Label( "return" );

        return Verify( completer, compiler, "body finally = 1", wait => Body(
            TryFinally( Block( wait( Constant( 1 ) ), Log( "body" ), Return( exit ) ), Log( "finally" ) ),
            Log( "skipped" ),
            Label( exit ),
            Constant( 1 ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Return_ShouldLeaveOnlyItsOwnLambda( CompleterType completer, CompilerType compiler )
    {
        var (exit, inner) = (Label( typeof( int ), "return" ), Label( typeof( int ), "inner" ));

        return Verify( completer, compiler, "after = 5", wait => Body(
            TryFinally(
                Block(
                    wait( Constant( 1 ) ),
                    IfThen( Constant( false ), Return( exit, Constant( 1 ) ) ),
                    Invoke( Lambda<Func<int>>( Block( Return( inner, Constant( 2 ) ), Label( inner, Constant( 3 ) ) ) ) ) ),
                Empty() ),
            Log( "after" ),
            Label( exit, Constant( 5 ) ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Return_ShouldKeepItsType_InALambda( CompleterType completer, CompilerType compiler )
    {
        var (exit, inner) = (Label( typeof( int ), "return" ), Label( typeof( string ), "inner" ));

        return Verify( completer, compiler, "= 5", wait => Body(
            IfThen( Constant( false ), Return( exit, wait( Constant( 1 ) ) ) ),
            Invoke( Lambda<Func<string>>( Block( IfThen( Constant( true ), Return( inner, Constant( "text" ) ) ), Label( inner, Constant( "" ) ) ) ) ),
            Label( exit, Constant( 5 ) ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Return_ShouldLeaveOnlyItsOwnBlock_WhenBlocksAreNested( CompleterType completer, CompilerType compiler )
    {
        var (exit, inner) = (Label( typeof( int ), "return" ), Label( typeof( string ), "inner" ));
        var text = Variable( typeof( string ), "text" );

        Expression Wait( Expression value ) => Await( AsyncHelper.Completer( Constant( completer ), value ) );

        var block = BlockAsync(
            [text],
            Assign( text, Await( BlockAsync(
                Wait( Constant( 1 ) ),
                IfThen( Constant( true ), Return( inner, Constant( "seven" ) ) ),
                Log( "skipped" ),
                Label( inner, Constant( "" ) ) ) ) ),
            Log( "after" ),
            IfThen( Equal( text, Constant( "seven" ) ), Return( exit, Constant( 7 ) ) ),
            Log( "skipped" ),
            Label( exit, Constant( 0 ) ) );

        var result = await Lambda<Func<Task<int>>>( block ).Compile( compiler )();

        Assert.AreEqual( "after = 7", Describe( result ) );
    }

    // Using and foreach

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Using_ShouldDispose_OnGoto( CompleterType completer, CompilerType compiler )
    {
        var done = Label( "done" );

        return Verify( completer, compiler, "body disposed done = 1", wait => Body(
            Using( Constant( new Resource( _log ) ), Block( wait( Constant( 1 ) ), Log( "body" ), Goto( done ) ) ),
            Log( "skipped" ),
            Label( done ),
            Log( "done" ),
            Constant( 1 ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Using_ShouldDispose_OnReturn( CompleterType completer, CompilerType compiler )
    {
        var exit = Label( typeof( int ), "return" );

        return Verify( completer, compiler, "body disposed = 7", wait => Body(
            Using( Constant( new Resource( _log ) ), Block( Log( "body" ), Return( exit, wait( Constant( 7 ) ) ) ) ),
            Log( "skipped" ),
            Label( exit, Constant( 0 ) ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task ForEach_ShouldDispose_OnGoto( CompleterType completer, CompilerType compiler )
    {
        var (done, item) = (Label( "done" ), Variable( typeof( int ), "item" ));

        return Verify( completer, compiler, "item item disposed done = 1", wait => Body(
            ForEach( Constant( new Items( _log ) ), item, Block(
                wait( Constant( 1 ) ),
                Log( "item" ),
                IfThen( Equal( item, Constant( 2 ) ), Goto( done ) ) ) ),
            Log( "skipped" ),
            Label( done ),
            Log( "done" ),
            Constant( 1 ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task ForEach_ShouldDisposeEveryLevel_OnReturn( CompleterType completer, CompilerType compiler )
    {
        var exit = Label( typeof( int ), "return" );
        var (outer, inner) = (Variable( typeof( int ), "outer" ), Variable( typeof( int ), "inner" ));

        return Verify( completer, compiler, "disposed disposed disposed = 23", wait => Body(
            ForEach( Constant( new Items( _log ) ), outer,
                ForEach( Constant( new Items( _log ) ), inner, Block(
                    wait( Constant( 1 ) ),
                    IfThen( AndAlso( Equal( outer, Constant( 2 ) ), Equal( inner, Constant( 3 ) ) ),
                        Return( exit, Add( Multiply( outer, Constant( 10 ) ), inner ) ) ) ) ) ),
            Log( "skipped" ),
            Label( exit, Constant( 0 ) ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Jumps_ShouldWork_WhenTheAwaitIsElsewhere( CompleterType completer, CompilerType compiler )
    {
        var (exit, item) = (Label( typeof( int ), "return" ), Variable( typeof( int ), "item" ));

        // The foreach has no await, so it is not split into states, but its return still has to
        // reach a label in a block that is.
        return Verify( completer, compiler, "disposed = 2", wait => Body(
            wait( Constant( 1 ) ),
            ForEach( Constant( new Items( _log ) ), item,
                IfThen( Equal( item, Constant( 2 ) ), Return( exit, item ) ) ),
            wait( Constant( 1 ) ),
            Log( "skipped" ),
            Label( exit, Constant( 0 ) ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public Task Continue_ShouldDispose_WhenTheUsingHasNoAwait( CompleterType completer, CompilerType compiler )
    {
        var (item, breakLabel, continueLabel) = (Variable( typeof( int ), "item" ), Label( "break" ), Label( "continue" ));

        return Verify( completer, compiler, "disposed disposed disposed disposed = 1", wait => Body(
            ForEach( Constant( new Items( _log ) ), item, Block(
                wait( Constant( 1 ) ),
                Using( Constant( new Resource( _log ) ), Continue( continueLabel ) ),
                Log( "skipped" ) ), breakLabel, continueLabel ),
            Constant( 1 ) ) );
    }

    // Helpers

    private delegate Expression Awaiting( Expression value );

    private async Task Verify(
        CompleterType completer,
        CompilerType compiler,
        string expected,
        Func<Awaiting, (ParameterExpression[] Variables, Expression[] Expressions)> build,
        bool compareWithSync = true )
    {
        if ( compareWithSync )
        {
            var (variables, expressions) = build( value => value );
            var sync = Lambda<Func<int>>( Block( variables, expressions ) ).Compile( CompilerType.Interpret )();

            Assert.AreEqual( expected, Describe( sync ), "The expectation is not what an ordinary block does." );
            _log.Clear();
        }

        var (asyncVariables, asyncExpressions) = build( value => Await( AsyncHelper.Completer( Constant( completer ), value ) ) );
        var result = await Lambda<Func<Task<int>>>( BlockAsync( asyncVariables, asyncExpressions ) ).Compile( compiler )();

        Assert.AreEqual( expected, Describe( result ) );
    }

    private string Describe( int result ) => string.Join( ' ', [.. _log, "=", result] );

    private static (ParameterExpression[], Expression[]) Body( params Expression[] expressions ) => ([], expressions);

    private static (ParameterExpression[], Expression[]) Body( ParameterExpression[] variables, params Expression[] expressions ) => (variables, expressions);

    private MethodCallExpression Log( string text ) => Call( Constant( _log ), AddMethod, Constant( text ) );

    public sealed class Resource( List<string> log, string name = "disposed" ) : IDisposable
    {
        public void Dispose() => log.Add( name );
    }

    public sealed class Items( List<string> log, string name = "disposed" ) : IEnumerable<int>
    {
        public IEnumerator<int> GetEnumerator()
        {
            try
            {
                yield return 1;
                yield return 2;
                yield return 3;
            }
            finally
            {
                log.Add( name );
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
