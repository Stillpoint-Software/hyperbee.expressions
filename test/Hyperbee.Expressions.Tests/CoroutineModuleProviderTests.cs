using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.Compiler;
using Hyperbee.Expressions.CompilerServices;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

// A compiler that saves its output names the module that state machines belong in. The tests
// that save a file are in the compiler's own repository. These cover what it relies on.

[TestClass]
public class CoroutineModuleProviderTests
{
    [TestMethod]
    public async Task AsyncBlock_ShouldUseTheCompilersModule()
    {
        var builder = new Builder();
        var block = BlockAsync( Await( Call( typeof( Task ), nameof( Task.Delay ), null, Constant( 1 ) ) ), Constant( 7 ) );

        var own = Reduce( block, builder );
        var shared = block.Reduce();

        Assert.HasCount( 1, builder.Module.GetTypes() );
        Assert.AreNotSame( shared, own, "A machine in the compiler's module was shared." );
        Assert.AreSame( shared, block.Reduce() );

        Assert.AreEqual( 7, await Lambda<Func<Task<int>>>( own ).Compile()() );
        Assert.AreEqual( 7, await Lambda<Func<Task<int>>>( shared ).Compile()() );
    }

    [TestMethod]
    public void EnumerableBlock_ShouldUseTheCompilersModule()
    {
        var builder = new Builder();
        var block = BlockEnumerable( YieldReturn( Constant( 1 ) ), YieldReturn( Constant( 2 ) ) );

        var own = Reduce( block, builder );
        var shared = block.Reduce();

        Assert.HasCount( 1, builder.Module.GetTypes() );
        Assert.AreNotSame( shared, own, "A machine in the compiler's module was shared." );
        Assert.AreSame( shared, block.Reduce() );

        Assert.AreEqual( 3, Lambda<Func<IEnumerable<int>>>( Convert( own, typeof( IEnumerable<int> ) ) ).Compile()().Sum() );
    }

    [TestMethod]
    public void EnumerableBlock_ShouldCarryACell_WhenALoopDeclaresItsOwnVariable()
    {
        // The scan can't see that the loop declares i, so i must not stop the cell

        var cell = Parameter( typeof( StrongBox<int> ), "cell" );
        var i = Variable( typeof( int ), "i" );

        var block = BlockEnumerable( For( [i], Assign( i, Constant( 0 ) ), LessThan( i, Field( cell, "Value" ) ), PostIncrementAssign( i ), YieldReturn( i ) ) );
        var own = Reduce( block, new Builder() );

        var run = Lambda<Func<StrongBox<int>, IEnumerable<int>>>( Convert( own, typeof( IEnumerable<int> ) ), cell ).Compile();

        Assert.AreEqual( "0,1,2", string.Join( ",", run( new StrongBox<int>( 3 ) ) ) );
    }

    [TestMethod]
    public void Block_ShouldNameTheVariable_ItCannotShare()
    {
        // Compilers turn a shared variable into a cell first. This one was left as it is.

        var k = Variable( typeof( int ), "k" );
        var error = Assert.ThrowsExactly<NotSupportedException>( () => Reduce( BlockAsync( Assign( k, Constant( 1 ) ) ), new Builder() ) );

        Assert.Contains( "'k'", error.Message );
    }

    [TestMethod]
    [DataRow( "blocks side by side" )]
    [DataRow( "a block in the scope of the other" )]
    [DataRow( "a parameter and a block" )]
    [DataRow( "a catch and a block" )]
    [DataRow( "two loops" )]
    [DataRow( "two async blocks" )]
    public async Task Method_ShouldShareAVariable_ThatIsDeclaredMoreThanOnce( string name )
    {
        var x = Variable( typeof( int ), "x" );
        var error = Variable( typeof( Exception ), "error" );

        Expression body = name switch
        {
            "blocks side by side" => Add( Declare( 1, Shared() ), Declare( 2, Shared() ) ),
            "a block in the scope of the other" => Declare( 1, Add( Declare( 2, Shared() ), Shared() ) ),
            "a parameter and a block" => Invoke( Lambda<Func<int, int>>( Add( Declare( 2, Shared() ), Shared() ), x ), Constant( 1 ) ),
            "a catch and a block" => Add( Caught( "a" ), Caught( "bb" ) ),
            "two loops" => Block( Loop( 1 ), Loop( 2 ), Constant( 3 ) ),
            _ => Add( Outer( 1 ), Outer( 2 ) )
        };

        var type = AssemblyBuilder
            .DefineDynamicAssembly( new AssemblyName( "Methods" ), AssemblyBuilderAccess.Run )
            .DefineDynamicModule( "Methods" )
            .DefineType( "Methods", TypeAttributes.Public );

        var method = type.DefineMethod( "Run", MethodAttributes.Public | MethodAttributes.Static, typeof( int ), Type.EmptyTypes );
        var lambda = Lambda<Func<int>>( body );

        HyperbeeCompiler.CompileToMethod( lambda, method );

        Assert.AreEqual( 3, await Task.Run( () => (int) type.CreateType().GetMethod( "Run" )!.Invoke( null, null )! ) );
        Assert.AreEqual( 3, HyperbeeCompiler.Compile( lambda )() );
        Assert.AreEqual( 3, lambda.Compile()() );

        Expression Declare( int value, Expression inner ) => Block( [x], Assign( x, Constant( value ) ), inner );
        Expression Shared( Expression value = null ) => Property( BlockAsync( Await( Call( typeof( Task ), nameof( Task.Delay ), null, Constant( 1 ) ) ), value ?? x ), "Result" );
        Expression Loop( int value ) => ForEach( NewArrayInit( typeof( int ), Constant( value ) ), x, Shared() );
        Expression Outer( int value ) => Property( BlockAsync( [x], Assign( x, Constant( value ) ), Await( BlockAsync( Await( Call( typeof( Task ), nameof( Task.Delay ), null, Constant( 1 ) ) ), x ) ) ), "Result" );

        Expression Caught( string message ) => TryCatch(
            Throw( New( typeof( Exception ).GetConstructor( [typeof( string )] )!, Constant( message ) ), typeof( int ) ),
            Catch( error, Shared( Property( Property( error, "Message" ), "Length" ) ) ) );
    }

    [TestMethod]
    public void AwaitBinder_ShouldBeRecreated_FromItsExpression()
    {
        foreach ( var type in new[] { typeof( Task ), typeof( Task<int> ), typeof( ValueTask<int> ), typeof( YieldAwaitable ) } )
        {
            var binder = AwaitBinder.ForType( type );
            var recreated = Lambda<Func<AwaitBinder>>( ((IRecreatableConstant) binder).ToExpression() ).Compile()();

            Assert.AreSame( binder, recreated, type.Name );
        }
    }

    private static Expression Reduce( Expression block, ICoroutineDelegateBuilder builder )
    {
        using ( CoroutineBuilderContext.SetScope( builder ) )
            return block.Reduce();
    }

    private sealed class Builder : ICoroutineDelegateBuilder, ICoroutineMethodBuilder, ICoroutineModuleProvider
    {
        public ModuleBuilder Module { get; } = AssemblyBuilder
            .DefineDynamicAssembly( new AssemblyName( "CompilerModule" ), AssemblyBuilderAccess.Run )
            .DefineDynamicModule( "CompilerModule" );

        public Delegate Create( LambdaExpression lambda ) => throw new NotSupportedException( "The body belongs in the type." );

        public object[] Emit( IReadOnlyList<ParameterExpression> parameters, Expression body, Type returnType, MethodBuilder method, FieldInfo constantsField ) =>
            HyperbeeCompiler.CompileToInstanceMethod( parameters, body, returnType, method, constantsField );
    }
}
