using System.Linq.Expressions;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// A caller that stops early, with <c>First()</c>, <c>Take</c> or a <c>break</c>, disposes the
/// sequence. The finally blocks that it stopped inside run, and nothing else does.
/// </summary>
[TestClass]
public class BlockYieldDisposeTests
{
    private readonly record struct Case( Func<Tracer, Expression[]> Build, int Take, string Expected );

    private static readonly Dictionary<string, Case> Cases = new()
    {
        ["no try"] = new( t => [t.Yield( 1 ), t.Log( "after" ), t.Yield( 2 )], 1, "" ),

        ["no try, last item"] = new( t => [t.Yield( 1 ), t.Yield( 2 ), t.Log( "after" )], 2, "" ),

        ["in a condition"] = new( t => [IfThen( Constant( true ), Block( t.Yield( 1 ), t.Log( "in" ) ) ), t.Log( "after" ), t.Yield( 2 )], 1, "" ),

        ["in a loop"] = new( t =>
        {
            var count = Variable( typeof( int ), "count" );
            return
            [
                Block( [count],
                    Assign( count, Constant( 0 ) ),
                    While( LessThan( PreIncrementAssign( count ), Constant( 5 ) ), Block( t.Yield( 1 ), t.Log( "pass" ) ) ) )
            ];
        }, 2, "pass" ),

        ["code that throws"] = new( t => [t.Yield( 1 ), Fail(), t.Yield( 2 )], 1, "" ),

        ["after a try"] = new( t => [TryFinally( t.Yield( 1 ), t.Log( "finally" ) ), t.Yield( 2 ), t.Log( "after" ), t.Yield( 3 )], 2, "finally" ),

        ["try and catch"] = new( t =>
            [TryCatch( Block( typeof( void ), t.Yield( 1 ), t.Log( "after" ), t.Yield( 2 ) ), Catch( typeof( Exception ), t.Log( "catch" ) ) )], 1, "" ),

        ["in a catch"] = new( t =>
            [TryCatch( Fail(), Catch( typeof( Exception ), Block( typeof( void ), t.Yield( 1 ), t.Log( "after" ), t.Yield( 2 ) ) ) )], 1, "" ),

        ["in a catch, with a finally"] = new( t =>
        [
            TryCatchFinally( Fail(), t.Log( "finally" ), Catch( typeof( Exception ), Block( typeof( void ), t.Yield( 1 ), t.Log( "after" ) ) ) ),
            t.Log( "end" ),
            t.Yield( 2 )
        ], 1, "finally" ),

        ["try with a finally, in a catch with a finally"] = new( t =>
        [
            TryFinally(
                TryCatchFinally( Fail(), t.Log( "middle" ), Catch( typeof( Exception ), TryFinally( Block( typeof( void ), t.Yield( 1 ), t.Log( "after" ) ), t.Log( "inner" ) ) ) ),
                t.Log( "outer" ) )
        ], 1, "inner middle outer" ),

        ["try and catch, in a try with a finally"] = new( t =>
        [
            TryFinally(
                TryCatch( Block( typeof( void ), t.Yield( 1 ), t.Log( "after" ) ), Catch( typeof( Exception ), t.Log( "catch" ) ) ),
                t.Log( "finally" ) )
        ], 1, "finally" ),

        ["in a finally"] = new( t =>
        [
            TryFinally(
                TryFinally( t.Log( "body" ), Block( typeof( void ), t.Yield( 1 ), t.Log( "rest" ), t.Yield( 2 ), t.Log( "end" ) ) ),
                t.Log( "outer" ) ),
            t.Log( "after" )
        ], 1, "body rest end outer" ),

        ["a finally that yields"] = new( t =>
        [
            TryFinally( Block( typeof( void ), t.Yield( 1 ), t.Log( "after" ) ), Block( typeof( void ), t.Log( "a" ), t.Yield( 2 ), t.Log( "b" ) ) ),
            t.Log( "end" )
        ], 1, "a b" ),

        ["a try inside a finally"] = new( t =>
        [
            TryFinally( t.Log( "body" ), Block( typeof( void ), TryFinally( t.Yield( 1 ), t.Log( "inner" ) ), t.Log( "rest" ) ) ),
            t.Log( "after" )
        ], 1, "body inner rest" ),

        ["a finally that throws"] = new( t =>
        [
            TryCatch(
                TryFinally( Block( typeof( void ), t.Yield( 1 ), t.Log( "after" ) ), Block( typeof( void ), t.Log( "finally" ), Fail() ) ),
                Catch( typeof( Exception ), t.Log( "catch" ) ) ),
            t.Log( "end" ),
            t.Yield( 2 )
        ], 1, "finally failed" ),

        ["a finally that throws, inside another"] = new( t =>
        [
            TryFinally(
                TryFinally( Block( typeof( void ), t.Yield( 1 ), t.Log( "after" ) ), Block( typeof( void ), t.Log( "inner" ), Fail() ) ),
                t.Log( "outer" ) )
        ], 1, "inner outer failed" ),

        ["using"] = new( t => [Using( Constant( t ), Block( typeof( void ), t.Yield( 1 ), t.Log( "after" ) ) ), t.Log( "end" )], 1, "disposed" ),

        ["fault"] = new( t => [TryFault( Block( typeof( void ), t.Yield( 1 ), t.Log( "after" ) ), t.Log( "fault" ) ), t.Log( "end" )], 1, "" )
    };

    public static IEnumerable<object[]> Data =>
        from name in Cases.Keys
        from compiler in Enum.GetValues<CompilerType>()
        select new object[] { name, compiler };

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public void Dispose_ShouldRunOnlyWhatIsPending( string name, CompilerType compiler )
    {
        foreach ( var emit in new[] { true, false } )
        {
            var (build, take, expected) = Cases[name];
            var trace = new Tracer();

            var block = BlockEnumerable( build( trace ), new ExpressionRuntimeOptions { EmitMoveNextIntoType = emit } );
            var items = Lambda<Func<IEnumerable<int>>>( block ).Compile( compiler );

            try
            {
                Assert.AreEqual( take, items().Take( take ).Count() );
            }
            catch ( InvalidOperationException )
            {
                trace.Add( "failed" );
            }

            Assert.AreEqual( expected, string.Join( " ", trace.Steps ), $"emit: {emit}" );
        }
    }

    private static Expression Fail() => Throw( New( typeof( InvalidOperationException ) ) );

    public sealed class Tracer : IDisposable
    {
        public List<string> Steps { get; } = [];

        public void Add( string step ) => Steps.Add( step );
        public void Dispose() => Add( "disposed" );

        public Expression Log( string step ) => Call( Constant( this ), nameof( Add ), null, Constant( step ) );
        public Expression Yield( int value ) => Block( typeof( void ), YieldReturn( Constant( value ) ) );
    }
}
