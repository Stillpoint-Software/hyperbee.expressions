using System.Linq.Expressions;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// The type of a constant is the type of its value, which can be one that is not public. The
/// task of an async method that returns nothing is a <c>Task&lt;VoidTaskResult&gt;</c>, for example,
/// and <c>VoidTaskResult</c> is internal to the runtime.
/// </summary>
[TestClass]
public class NonPublicTypeTests
{
    private static readonly CompilerType[] Compilers =
        [CompilerType.Fast, CompilerType.System, CompilerType.Interpret, CompilerType.Hyperbee];

    // Tasks without a result

    private static readonly Dictionary<string, Func<Task>> Tasks = new()
    {
        ["CompletedTask"] = () => Task.CompletedTask,
        ["Async method"] = PauseAsync,
        ["Run"] = () => Task.Run( PauseAsync ),
        ["Unwrap"] = () => Task.FromResult( PauseAsync() ).Unwrap(),
        ["Delay"] = () => Task.Delay( 1 ),
        ["WhenAll"] = () => Task.WhenAll( PauseAsync(), PauseAsync() ),
        ["ContinueWith"] = () => PauseAsync().ContinueWith( _ => { } )
    };

    public static IEnumerable<object[]> TaskData =>
        from task in Tasks.Keys
        from compiler in Compilers
        select new object[] { task, compiler };

    public static IEnumerable<object[]> CompilerData =>
        from compiler in Compilers
        select new object[] { compiler };

    public static IEnumerable<object[]> OptionsData =>
        from compiler in Compilers
        from emitIntoType in new[] { false, true }
        from collectible in new[] { false, true }
        select new object[] { compiler, emitIntoType, collectible };

    [TestMethod]
    [DynamicData( nameof( TaskData ) )]
    public void Await_ShouldHaveNoResult_WhenTheTaskConstantHasNone( string task, CompilerType compiler )
    {
        var await = Await( Constant( Tasks[task]() ) );

        Assert.AreEqual( typeof( void ), await.Type );

        Lambda<Action>( await ).Compile( compiler )();
    }

    [TestMethod]
    [DynamicData( nameof( TaskData ) )]
    public async Task BlockAsync_ShouldAwaitATaskConstant( string task, CompilerType compiler )
    {
        var block = BlockAsync( Await( Constant( Tasks[task]() ) ), Constant( 42 ) );

        Assert.AreEqual( 42, await Lambda<Func<Task<int>>>( block ).Compile( compiler )() );
    }

    [TestMethod]
    [DynamicData( nameof( TaskData ) )]
    public async Task BlockAsync_ShouldBeATask_WhenItEndsWithATaskConstant( string task, CompilerType compiler )
    {
        var block = BlockAsync( Await( Constant( Tasks[task]() ) ) );

        Assert.AreEqual( typeof( Task ), block.Type );

        await Lambda<Func<Task>>( block ).Compile( compiler )();
    }

    [TestMethod]
    [DynamicData( nameof( TaskData ) )]
    public async Task BlockAsync_ShouldAwaitATaskThatABlockReturns( string task, CompilerType compiler )
    {
        var block = BlockAsync( Await( Await( BlockAsync( Constant( Tasks[task]() ) ) ) ), Constant( 42 ) );

        Assert.AreEqual( 42, await Lambda<Func<Task<int>>>( block ).Compile( compiler )() );
    }

    [TestMethod]
    [DynamicData( nameof( TaskData ) )]
    public void BlockEnumerable_ShouldYieldATaskConstant( string task, CompilerType compiler )
    {
        var value = Tasks[task]();
        var block = BlockEnumerable( YieldReturn( Constant( value ) ) );

        Assert.AreSame( value, Lambda<Func<IEnumerable<Task>>>( block ).Compile( compiler )().Single() );
    }

    [TestMethod]
    [DynamicData( nameof( CompilerData ) )]
    public async Task BlockAsync_ShouldThrow_WhenATaskConstantFails( CompilerType compiler )
    {
        var block = BlockAsync( Await( Constant( FailAsync() ) ), Constant( 42 ) );
        var compiled = Lambda<Func<Task<int>>>( block ).Compile( compiler );

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>( () => compiled() );
        Assert.AreEqual( "failed", exception.Message );
    }

    [TestMethod]
    [DynamicData( nameof( OptionsData ) )]
    public async Task BlockAsync_ShouldAwaitAResultOfAPrivateClass( CompilerType compiler, bool emitIntoType, bool collectible )
    {
        var block = BlockAsync(
            new Expression[] { Name( Await( Constant( LaterAsync( new PrivateClass( "one" ) ) ) ) ) },
            Options( emitIntoType, collectible ) );

        Assert.AreEqual( "one", await Lambda<Func<Task<string>>>( block ).Compile( compiler )() );
    }

    [TestMethod]
    [DynamicData( nameof( OptionsData ) )]
    public async Task BlockAsync_ShouldKeepAPrivateStruct( CompilerType compiler, bool emitIntoType, bool collectible )
    {
        // var value = await task;
        // await pause;
        // return value;

        var value = Variable( typeof( PrivateStruct ), "value" );

        var block = BlockAsync(
            new[] { value },
            new Expression[]
            {
                Assign( value, Await( Constant( LaterAsync( new PrivateStruct( "one" ) ) ) ) ),
                Await( Constant( PauseAsync(), typeof( Task ) ) ),
                value
            },
            Options( emitIntoType, collectible ) );

        var compiled = Lambda<Func<Task<PrivateStruct>>>( block ).Compile( compiler );

        Assert.AreEqual( "one", (await compiled()).Name );
    }

    [TestMethod]
    [DynamicData( nameof( OptionsData ) )]
    public async Task BlockAsync_ShouldAwaitAValueTaskOfAPrivateClass( CompilerType compiler, bool emitIntoType, bool collectible )
    {
        var task = new ValueTask<PrivateClass>( LaterAsync( new PrivateClass( "one" ) ) );
        var block = BlockAsync( new Expression[] { Name( Await( Constant( task ) ) ) }, Options( emitIntoType, collectible ) );

        Assert.AreEqual( "one", await Lambda<Func<Task<string>>>( block ).Compile( compiler )() );
    }

    [TestMethod]
    [DynamicData( nameof( OptionsData ) )]
    public void BlockEnumerable_ShouldYieldAPrivateClass( CompilerType compiler, bool emitIntoType, bool collectible )
    {
        var block = BlockEnumerable(
            new Expression[]
            {
                YieldReturn( Constant( new PrivateClass( "one" ) ) ),
                YieldReturn( Constant( new PrivateClass( "two" ) ) )
            },
            Options( emitIntoType, collectible ) );

        var values = Lambda<Func<IEnumerable<PrivateClass>>>( block ).Compile( compiler )();

        // Twice, because the second enumerator is a copy

        Assert.AreEqual( "one two", string.Join( " ", values.Select( value => value.Name ) ) );
        Assert.AreEqual( "one two", string.Join( " ", values.Select( value => value.Name ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( OptionsData ) )]
    public void BlockEnumerable_ShouldYieldAPrivateStruct( CompilerType compiler, bool emitIntoType, bool collectible )
    {
        var value = Variable( typeof( PrivateStruct ), "value" );

        var block = BlockEnumerable(
            new[] { value },
            new Expression[]
            {
                Assign( value, Constant( new PrivateStruct( "one" ) ) ),
                YieldReturn( value ),
                YieldReturn( value )
            },
            Options( emitIntoType, collectible ) );

        var values = Lambda<Func<IEnumerable<PrivateStruct>>>( block ).Compile( compiler )();

        Assert.AreEqual( "one one", string.Join( " ", values.Select( item => item.Name ) ) );
    }

    [TestMethod]
    public void BlockAsync_ShouldStillUseTheModuleOfTheOptions_WhenEveryTypeIsPublic()
    {
        var provider = new CountingProvider();
        var block = BlockAsync( new Expression[] { Await( Constant( Task.CompletedTask ) ) }, new ExpressionRuntimeOptions { ModuleBuilderProvider = provider } );

        var stateMachine = (BlockExpression) block.Reduce();

        Assert.AreEqual( 1, provider.Count );
        Assert.AreEqual( provider.Module.Assembly.FullName, stateMachine.Variables[0].Type.Assembly.FullName );
    }

    private static ExpressionRuntimeOptions Options( bool emitIntoType, bool collectible ) => new()
    {
        EmitMoveNextIntoType = emitIntoType,
        ModuleBuilderProvider = collectible ? new CollectibleModuleBuilderProvider() : DefaultModuleBuilderProvider.Instance
    };

    private static MemberExpression Name( Expression value ) => Property( value, "Name" );

    private static async Task PauseAsync() => await Task.Delay( 1 );

    private static async Task FailAsync()
    {
        await Task.Yield();
        throw new InvalidOperationException( "failed" );
    }

    private static async Task<T> LaterAsync<T>( T value )
    {
        await Task.Delay( 1 );
        return value;
    }

    private sealed class PrivateClass( string name )
    {
        public string Name { get; } = name;
    }

    private readonly struct PrivateStruct( string name )
    {
        public string Name { get; } = name;
    }

    private sealed class CountingProvider : IModuleBuilderProvider
    {
        private readonly CollectibleModuleBuilderProvider _provider = new();

        public int Count { get; private set; }
        public System.Reflection.Emit.ModuleBuilder Module { get; private set; }

        public System.Reflection.Emit.ModuleBuilder GetModuleBuilder( ModuleKind kind )
        {
            Count++;
            return Module = _provider.GetModuleBuilder( kind );
        }
    }
}
