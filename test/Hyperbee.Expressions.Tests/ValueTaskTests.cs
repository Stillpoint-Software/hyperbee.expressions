using System.Linq.Expressions;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

[TestClass]
public class ValueTaskTests
{
    public static IEnumerable<object[]> Data =>
        from compiler in Enum.GetValues<CompilerType>()
        from completes in new[] { true, false }
        from configureAwait in new[] { true, false }
        select new object[] { compiler, completes, configureAwait };

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public async Task Await_ShouldWaitForAValueTask( CompilerType compiler, bool completes, bool configureAwait )
    {
        var log = new List<string>();
        var block = BlockAsync( Await( Wait( log, completes ), configureAwait ), Add( Constant( log ), "after" ), Constant( 1 ) );

        await Lambda<Func<Task<int>>>( block ).Compile( compiler )();

        Assert.AreEqual( "waited,after", string.Join( ",", log ) );
    }

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public async Task Await_ShouldReturnTheResultOfAValueTask( CompilerType compiler, bool completes, bool configureAwait )
    {
        var block = BlockAsync( Expression.Add( Await( Read( completes ), configureAwait ), Constant( 1 ) ) );

        Assert.AreEqual( 5, await Lambda<Func<Task<int>>>( block ).Compile( compiler )() );
    }

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public void Await_ShouldBlock_OutsideAnAsyncBlock( CompilerType compiler, bool completes, bool configureAwait )
    {
        var log = new List<string>();
        var body = Block( Await( Wait( log, completes ), configureAwait ), Add( Constant( log ), "after" ), Await( Read( completes ), configureAwait ) );

        Assert.AreEqual( 4, Lambda<Func<int>>( body ).Compile( compiler )() );
        Assert.AreEqual( "waited,after", string.Join( ",", log ) );
    }

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public async Task Await_ShouldThrowWhatAValueTaskThrows( CompilerType compiler, bool completes, bool configureAwait )
    {
        var failing = Call( typeof( ValueTaskTests ), nameof( FailAsync ), null, Constant( completes ) );
        var block = BlockAsync( Await( failing, configureAwait ), Constant( 1 ) );

        await Assert.ThrowsExactlyAsync<InvalidOperationException>( () => Lambda<Func<Task<int>>>( block ).Compile( compiler )() );
    }

    private static Expression Wait( List<string> log, bool completes ) =>
        Call( typeof( ValueTaskTests ), nameof( WaitAsync ), null, Constant( log ), Constant( completes ) );

    private static Expression Read( bool completes ) => Call( typeof( ValueTaskTests ), nameof( ReadAsync ), null, Constant( completes ) );

    private static Expression Add( Expression log, string text ) => Call( log, "Add", null, Constant( text ) );

    public static async ValueTask WaitAsync( List<string> log, bool completes )
    {
        if ( !completes )
            await Task.Delay( 5 );

        log.Add( "waited" );
    }

    public static async ValueTask<int> ReadAsync( bool completes )
    {
        if ( !completes )
            await Task.Delay( 5 );

        return 4;
    }

    public static async ValueTask FailAsync( bool completes )
    {
        if ( !completes )
            await Task.Delay( 5 );

        throw new InvalidOperationException();
    }
}
