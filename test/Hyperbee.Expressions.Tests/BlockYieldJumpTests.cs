using System.Linq.Expressions;
using System.Reflection;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// Jumps in an enumerable block, which is split into states like an async one. A yield break is
/// a jump too: it leaves the whole block, and runs each finally on the way, as in C#.
/// </summary>
[TestClass]
public class BlockYieldJumpTests
{
    private static readonly MethodInfo AddMethod = typeof( List<string> ).GetMethod( nameof( List<string>.Add ) )!;

    private readonly List<string> _log = [];

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void Goto_ShouldRunEveryFinally( CompilerType compiler )
    {
        var done = Label( "done" );

        Verify( compiler, "1 inner outer done 3",
            TryFinally(
                Block(
                    TryFinally(
                        Block( YieldReturn( Constant( 1 ) ), Goto( done ), YieldReturn( Constant( 2 ) ) ),
                        Log( "inner" ) ),
                    Log( "skipped" ) ),
                Log( "outer" ) ),
            Log( "skipped" ),
            Label( done ),
            Log( "done" ),
            YieldReturn( Constant( 3 ) ) );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void Goto_ShouldRunFinally_WhenItLeavesACatch( CompilerType compiler )
    {
        var done = Label( "done" );

        Verify( compiler, "1 catch finally 2",
            TryCatchFinally(
                Block( typeof( void ), YieldReturn( Constant( 1 ) ), Throw( New( typeof( InvalidOperationException ) ) ) ),
                Log( "finally" ),
                Catch( typeof( InvalidOperationException ), Block( typeof( void ), Log( "catch" ), Goto( done ) ) ) ),
            Log( "skipped" ),
            Label( done ),
            YieldReturn( Constant( 2 ) ) );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void BreakAndContinue_ShouldRunFinally( CompilerType compiler )
    {
        var (breakLabel, continueLabel, count) = (Label( "break" ), Label( "continue" ), Variable( typeof( int ), "count" ));

        Verify( compiler, "finally 2 finally finally 9", [count],
            Loop(
                TryFinally(
                    Block(
                        PreIncrementAssign( count ),
                        IfThen( Equal( count, Constant( 1 ) ), Continue( continueLabel ) ),
                        IfThen( Equal( count, Constant( 3 ) ), Break( breakLabel ) ),
                        YieldReturn( count ) ),
                    Log( "finally" ) ),
                breakLabel, continueLabel ),
            YieldReturn( Constant( 9 ) ) );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void YieldBreak_ShouldRunEveryFinally( CompilerType compiler )
    {
        Verify( compiler, "1 inner outer",
            TryFinally(
                Block(
                    TryFinally(
                        Block( YieldReturn( Constant( 1 ) ), YieldBreak(), YieldReturn( Constant( 2 ) ) ),
                        Log( "inner" ) ),
                    Log( "skipped" ) ),
                Log( "outer" ) ),
            YieldReturn( Constant( 3 ) ) );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void YieldBreak_ShouldRunFinally_BeforeAnythingIsYielded( CompilerType compiler )
    {
        Verify( compiler, "finally",
            TryFinally( YieldBreak(), Log( "finally" ) ),
            YieldReturn( Constant( 1 ) ) );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void YieldBreak_ShouldRunFinally_WhenItLeavesACatch( CompilerType compiler )
    {
        Verify( compiler, "1 catch finally",
            TryCatchFinally(
                Block( typeof( void ), YieldReturn( Constant( 1 ) ), Throw( New( typeof( InvalidOperationException ) ) ) ),
                Log( "finally" ),
                Catch( typeof( InvalidOperationException ), Block( typeof( void ), Log( "catch" ), YieldBreak() ) ) ),
            YieldReturn( Constant( 2 ) ) );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void YieldBreak_ShouldDispose_InAUsingAndAForEach( CompilerType compiler )
    {
        var item = Variable( typeof( int ), "item" );

        Verify( compiler, "1 resource 2 resource items",
            ForEach( Constant( new BlockAsyncJumpTests.Items( _log, "items" ) ), item,
                Using( Constant( new BlockAsyncJumpTests.Resource( _log, "resource" ) ), Block(
                    YieldReturn( item ),
                    IfThen( Equal( item, Constant( 2 ) ), YieldBreak() ) ) ) ),
            YieldReturn( Constant( 9 ) ) );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void MoveNext_ShouldStayAtTheEnd_AfterAYieldBreak( CompilerType compiler )
    {
        using var enumerator = Compile( compiler, [],
            TryFinally( Block( YieldReturn( Constant( 1 ) ), YieldBreak() ), Log( "finally" ) ),
            YieldReturn( Constant( 2 ) ) ).GetEnumerator();

        Assert.IsTrue( enumerator.MoveNext() );
        Assert.IsFalse( enumerator.MoveNext() );
        Assert.IsFalse( enumerator.MoveNext() );
        Assert.AreEqual( "finally", string.Join( ' ', _log ) );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void MoveNext_ShouldStayAtTheEnd_HoweverTheSequenceEnded( CompilerType compiler )
    {
        using var finished = Compile( compiler, [], Log( "start" ), YieldReturn( Constant( 1 ) ) ).GetEnumerator();
        Assert.IsTrue( finished.MoveNext() );
        Assert.IsFalse( finished.MoveNext() );
        Assert.IsFalse( finished.MoveNext() );

        using var failed = Compile( compiler, [], Log( "start" ), YieldReturn( Constant( 1 ) ), Throw( New( typeof( InvalidOperationException ) ) ) ).GetEnumerator();
        Assert.IsTrue( failed.MoveNext() );
        Assert.ThrowsExactly<InvalidOperationException>( () => failed.MoveNext() );
        Assert.IsFalse( failed.MoveNext() );

        var disposed = Compile( compiler, [], Log( "start" ), YieldReturn( Constant( 1 ) ) ).GetEnumerator();
        disposed.Dispose();
        Assert.IsFalse( disposed.MoveNext() );

        Assert.AreEqual( "start start", string.Join( ' ', _log ) );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void Dispose_ShouldRunEveryFinallyOnce_WhenTheCallerStopsWhereAJumpWouldFollow( CompilerType compiler )
    {
        var done = Label( "done" );

        var source = Compile( compiler, [],
            TryFinally(
                Block(
                    TryFinally( Block( YieldReturn( Constant( 1 ) ), Goto( done ) ), Log( "inner" ) ),
                    Log( "skipped" ) ),
                Log( "outer" ) ),
            Label( done ),
            Log( "skipped" ),
            YieldReturn( Constant( 2 ) ) );

        Assert.AreEqual( 1, source.First() );
        Assert.AreEqual( "inner outer", string.Join( ' ', _log ) );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void Dispose_ShouldNotRunAFinallyAgain_AfterAJumpLeftIt( CompilerType compiler )
    {
        var done = Label( "done" );

        var source = Compile( compiler, [],
            TryFinally( Block( YieldReturn( Constant( 1 ) ), Goto( done ) ), Log( "finally" ) ),
            Label( done ),
            YieldReturn( Constant( 2 ) ),
            YieldReturn( Constant( 3 ) ) );

        Assert.AreEqual( 2, source.ElementAt( 1 ) );
        Assert.AreEqual( "finally", string.Join( ' ', _log ) );
    }

    // Helpers

    private void Verify( CompilerType compiler, string expected, params Expression[] expressions )
        => Verify( compiler, expected, [], expressions );

    // Enumerates twice, because the second enumerator must not see what the first one left.
    private void Verify( CompilerType compiler, string expected, ParameterExpression[] variables, params Expression[] expressions )
    {
        var source = Compile( compiler, variables, expressions );

        for ( var pass = 1; pass <= 2; pass++ )
        {
            _log.Clear();

            foreach ( var item in source )
                _log.Add( item.ToString() );

            Assert.AreEqual( expected, string.Join( ' ', _log ), $"Pass {pass}" );
        }
    }

    private static IEnumerable<int> Compile( CompilerType compiler, ParameterExpression[] variables, params Expression[] expressions )
        => Lambda<Func<IEnumerable<int>>>( BlockEnumerable( variables, expressions ) ).Compile( compiler )();

    private MethodCallExpression Log( string text ) => Call( Constant( _log ), AddMethod, Constant( text ) );
}
