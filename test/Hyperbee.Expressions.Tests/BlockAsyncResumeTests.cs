using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

[TestClass]
public class BlockAsyncResumeTests
{
    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public async Task AsyncBlock_ShouldKeepTheNextAwait_WhenItResumesBeforeTheFirstReturns( CompilerType compiler )
    {
        // The first await resumes before its registration returns, and the loop gets to the second
        // one. The interpreter writes "ref" arguments back after a call, which must not replace the
        // awaiter that is current by then.

        var later = new Queue<Action>();
        var index = Variable( typeof( int ), "i" );
        var log = Variable( typeof( string ), "log" );
        var breakLabel = Label( "breakLabel" );
        var concat = typeof( string ).GetMethod( nameof( string.Concat ), [typeof( object ), typeof( object )] )!;

        var block = BlockAsync(
            [index, log],
            Assign( log, Constant( "" ) ),
            Loop(
                Block(
                    IfThen( GreaterThanOrEqual( index, Constant( 3 ) ), Break( breakLabel ) ),
                    Assign( index, Await( New( typeof( Step ).GetConstructors()[0], Add( index, Constant( 1 ) ), Constant( later ) ) ) ),
                    Assign( log, Call( concat, log, Convert( index, typeof( object ) ) ) )
                ),
                breakLabel
            ),
            log
        );

        var task = Lambda<Func<Task<string>>>( block ).Compile( compiler )();

        for ( var count = 0; count < 10 && later.TryDequeue( out var resume ); count++ )
            resume();

        Assert.AreEqual( "123", await task.WaitAsync( TimeSpan.FromSeconds( 5 ) ) );
    }

    [TestMethod]
    [Timeout( 30000 )]
    [DynamicData( nameof( Awaitables ) )]
    public void AsyncBlock_ShouldWait_UntilWhatItAwaitsIsComplete( string kind, bool hasResult, CompilerType compiler )
    {
        var source = new TaskCompletionSource<int>();
        var after = new List<int>();

        Expression awaited = kind switch
        {
            "Task" => Constant( (Task) source.Task, typeof( Task ) ),
            "Task<T>" => Constant( source.Task, typeof( Task<int> ) ),
            "ValueTask" => Constant( new ValueTask( source.Task ) ),
            _ => Constant( new ValueTask<int>( source.Task ) )
        };

        var recordThread = Call( Constant( after ), "Add", null, Property( null, typeof( Environment ), nameof( Environment.CurrentManagedThreadId ) ) );

        var block = hasResult
            ? BlockAsync( Await( awaited ), recordThread, Constant( 7 ) )
            : BlockAsync( Block( typeof( void ), Await( awaited ) ), recordThread, Constant( 7 ) );

        var task = Lambda<Func<Task<int>>>( block ).Compile( compiler )();

        Assert.IsFalse( task.IsCompleted );
        Assert.AreEqual( 0, after.Count );

        // The block continues on the thread that completes the task, not on the one that started it

        var completer = new Thread( () => source.SetResult( 1 ) );
        completer.Start();
        completer.Join();

        Assert.IsTrue( task.Wait( TimeSpan.FromSeconds( 5 ) ) );
        Assert.AreEqual( 7, task.Result );
        Assert.AreEqual( completer.ManagedThreadId, after.Single() );
    }

    public static IEnumerable<object[]> Awaitables =>
        from kind in new[] { "Task", "Task<T>", "ValueTask", "ValueTask<T>" }
        from compiler in Enum.GetValues<CompilerType>()
        select new object[] { kind, kind.EndsWith( "<T>" ), compiler };

    public sealed class Step( int value, Queue<Action> later ) : ICriticalNotifyCompletion
    {
        public bool IsCompleted => false;
        public Step GetAwaiter() => this;
        public int GetResult() => value;
        public void OnCompleted( Action continuation ) => UnsafeOnCompleted( continuation );

        public void UnsafeOnCompleted( Action continuation )
        {
            if ( value == 1 )
                continuation();
            else
                later.Enqueue( continuation );
        }
    }
}
