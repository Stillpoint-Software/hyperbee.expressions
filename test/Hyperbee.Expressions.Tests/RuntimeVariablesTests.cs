using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.CompilerServices;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// RuntimeVariables gives a debugger the live variables of a block. In an async or enumerable
/// block they are fields, and it still has to read and write them.
/// </summary>
[TestClass]
public class RuntimeVariablesTests
{
    public static IEnumerable<object[]> Compilers =>
        from compiler in new[] { CompilerType.Fast, CompilerType.System, CompilerType.Interpret }
        from wait in new[] { true, false }
        select new object[] { compiler, wait };

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Async_ShouldReadAndWriteItsVariables( CompilerType compiler, bool wait )
    {
        var x = Variable( typeof( int ), "x" );
        var s = Variable( typeof( string ), "s" );
        var seen = "";

        var block = BlockAsync( [x, s],
            Assign( x, Constant( 1 ) ),
            Assign( s, Constant( "a" ) ),
            Wait( wait ),
            Hook( v => { seen = $"{v.Count} {v[0]} {v[1]}"; v[0] = 100; v[1] = "b"; }, x, s ),
            Wait( wait ),
            Call( typeof( string ).GetMethod( nameof( string.Concat ), [typeof( string ), typeof( string )] )!, s, Call( x, "ToString", null ) ) );

        Assert.AreEqual( "b100", await Lambda<Func<Task<string>>>( block ).Compile( compiler )() );
        Assert.AreEqual( "2 1 a", seen );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Async_ShouldReachAVariable_OfAnInnerBlock( CompilerType compiler, bool wait )
    {
        var x = Variable( typeof( int ), "x" );
        var y = Variable( typeof( int ), "y" );

        var block = BlockAsync( [x],
            Assign( x, Constant( 1 ) ),
            Block( [y],
                Assign( y, Constant( 2 ) ),
                Wait( wait ),
                Hook( v => { v[0] = (int) v[0] * 10; v[1] = (int) v[1] * 100; }, x, y ),
                Add( x, y ) ) );

        Assert.AreEqual( 210, await Lambda<Func<Task<int>>>( block ).Compile( compiler )() );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Async_ShouldReachAVariable_AroundTheBlock( CompilerType compiler, bool wait )
    {
        var x = Variable( typeof( int ), "x" );

        var body = Block( [x],
            Assign( x, Constant( 1 ) ),
            BlockAsync( Wait( wait ), Hook( v => v[0] = 100, x ), Add( x, Constant( 1 ) ) ) );

        Assert.AreEqual( 101, await Lambda<Func<Task<int>>>( body ).Compile( compiler )() );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Async_ShouldReachAVariable_FromANestedBlock( CompilerType compiler, bool wait )
    {
        var x = Variable( typeof( int ), "x" );

        var block = BlockAsync( [x],
            Assign( x, Constant( 1 ) ),
            Await( BlockAsync( Wait( wait ), Hook( v => v[0] = 100, x ), Constant( 0 ) ) ),
            Add( x, Constant( 1 ) ) );

        Assert.AreEqual( 101, await Lambda<Func<Task<int>>>( block ).Compile( compiler )() );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public async Task Async_ShouldReachAVariable_FromALambda( CompilerType compiler, bool wait )
    {
        var x = Variable( typeof( int ), "x" );

        var block = BlockAsync( [x],
            Assign( x, Constant( 1 ) ),
            Wait( wait ),
            Invoke( Lambda<Action>( Hook( v => v[0] = 100, x ) ) ),
            Add( x, Constant( 1 ) ) );

        Assert.AreEqual( 101, await Lambda<Func<Task<int>>>( block ).Compile( compiler )() );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public void Enumerable_ShouldReadAndWriteItsVariables( CompilerType compiler, bool useOuter )
    {
        var x = Variable( typeof( int ), "x" );

        Expression[] body = [
            Assign( x, Constant( 1 ) ),
            YieldReturn( x ),
            Hook( v => v[0] = (int) v[0] + 99, x ),
            YieldReturn( x )
        ];

        Expression block = useOuter
            ? Block( [x], BlockEnumerable( body ) )
            : BlockEnumerable( [x], body );

        CollectionAssert.AreEqual( new[] { 1, 100 }, Lambda<Func<IEnumerable<int>>>( block ).Compile( compiler )().ToArray() );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public async Task ClosureRewriter_ShouldKeepASharedVariable( CompilerType compiler )
    {
        // The hook is outside the async block, and the variable is in a cell because both use it.

        var x = Variable( typeof( int ), "x" );
        var y = Variable( typeof( int ), "y" );

        var lambda = Lambda<Func<Task<int>>>( Block( [x, y],
            Assign( x, Constant( 1 ) ),
            Assign( y, Constant( 1 ) ),
            Hook( v => { v[0] = 100; v[1] = 1000; }, x, y ),
            Hook( v => v[0] = (int) v[0] + 1, y ),
            Assign( x, Add( x, y ) ),
            BlockAsync( Wait( true ), Add( x, Constant( 1 ) ) ) ) );

        Assert.AreEqual( 1102, await CoroutineClosureRewriter.Rewrite( lambda ).Compile( compiler )() );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public async Task Async_ShouldRefuseAnIndexOutOfRange_AndAcceptNoVariables( CompilerType compiler )
    {
        var x = Variable( typeof( int ), "x" );
        var count = -1;

        var block = BlockAsync( [x],
            Wait( true ),
            Hook( v => count = v.Count ),
            Hook( v =>
            {
                Assert.ThrowsExactly<IndexOutOfRangeException>( () => v[1] );
                Assert.ThrowsExactly<IndexOutOfRangeException>( () => v[-1] = 1 );
            }, x ),
            x );

        Assert.AreEqual( 0, await Lambda<Func<Task<int>>>( block ).Compile( compiler )() );
        Assert.AreEqual( 0, count );
    }

    private static Expression Wait( bool wait ) =>
        wait ? Await( Constant( Task.Delay( 1 ), typeof( Task ) ) ) : Empty();

    private static InvocationExpression Hook( Action<IRuntimeVariables> hook, params ParameterExpression[] variables ) =>
        Invoke( Constant( hook ), RuntimeVariables( variables ) );
}
