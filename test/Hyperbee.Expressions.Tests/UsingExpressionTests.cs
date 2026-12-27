using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

[TestClass]
public class UsingExpressionTests
{
    private class TestDisposableResource : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose()
        {
            IsDisposed = true;
        }
    }

    private class ExplicitResource : IDisposable
    {
        public bool IsDisposed { get; private set; }

        void IDisposable.Dispose() => IsDisposed = true;
    }

    private struct StructResource( List<string> log ) : IDisposable
    {
        public int Uses;

        public readonly void Dispose() => log.Add( $"disposed after {Uses}" );
    }

    private bool _wasBodyExecuted;

    public void SetWasBodyExecuted()
    {
        _wasBodyExecuted = true;
    }

    [TestInitialize]
    public void Initialize()
    {
        _wasBodyExecuted = false;
    }


    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void UsingExpression_ShouldDisposeResource_AfterUse( CompilerType compiler )
    {
        // Arrange
        var resource = new TestDisposableResource();
        var disposableVariable = Variable( typeof( TestDisposableResource ) );
        var disposableExpression = Constant( resource, typeof( TestDisposableResource ) );

        var bodyExpression = Condition( Property( disposableVariable, nameof( TestDisposableResource.IsDisposed ) ), Constant( true ), Constant( false ) );

        // Act
        var usingExpression = Using( disposableVariable, disposableExpression, bodyExpression );

        var lambda = Lambda<Func<bool>>( usingExpression );
        var compiledLambda = lambda.Compile( compiler );

        var result = compiledLambda();

        // Assert
        Assert.IsFalse( result );
        Assert.IsTrue( resource.IsDisposed, "Resource should be disposed after using the expression." );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void UsingExpression_ShouldExecuteBodyExpression( CompilerType compiler )
    {
        // Arrange
        var resource = new TestDisposableResource();
        var disposableExpression = Constant( resource, typeof( TestDisposableResource ) );

        // Create a body expression that sets 'wasBodyExecuted' to true
        var bodyExpression = Call(
            Constant( this ),
            typeof( UsingExpressionTests ).GetMethod( nameof( SetWasBodyExecuted ) )!
        );

        // Act
        var usingExpression = Using( disposableExpression, bodyExpression );

        var lambda = Lambda<Action>( usingExpression );
        var compiledLambda = lambda.Compile( compiler );

        compiledLambda();

        // Assert
        Assert.IsTrue( _wasBodyExecuted, "The body expression should be executed." );
    }

    [TestMethod]
    [DataRow( CompleterType.Immediate, CompilerType.Fast )]
    [DataRow( CompleterType.Immediate, CompilerType.System )]
    [DataRow( CompleterType.Immediate, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Immediate, CompilerType.Interpret )]
    [DataRow( CompleterType.Deferred, CompilerType.Fast )]
    [DataRow( CompleterType.Deferred, CompilerType.System )]
    [DataRow( CompleterType.Deferred, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Deferred, CompilerType.Interpret )]
    public async Task UsingExpression_ShouldExecuteAsyncExpression( CompleterType completer, CompilerType compiler )
    {
        // Arrange
        var resource = new TestDisposableResource();
        var disposableExpression = Constant( resource, typeof( TestDisposableResource ) );

        var bodyExpression = BlockAsync(
            Await( AsyncHelper.Completer( Constant( completer ), Constant( 10 ) ) )
        );

        // Act
        var usingExpression = Using( disposableExpression, bodyExpression );

        var lambda = Lambda<Func<Task<int>>>( usingExpression );
        var compiledLambda = lambda.Compile( compiler );

        var result = await compiledLambda();

        // Assert
        Assert.AreEqual( 10, result );
    }

    [TestMethod]
    [DataRow( CompleterType.Immediate, CompilerType.Fast )]
    [DataRow( CompleterType.Immediate, CompilerType.System )]
    [DataRow( CompleterType.Immediate, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Immediate, CompilerType.Interpret )]
    [DataRow( CompleterType.Deferred, CompilerType.Fast )]
    [DataRow( CompleterType.Deferred, CompilerType.System )]
    [DataRow( CompleterType.Deferred, CompilerType.Hyperbee )]
    [DataRow( CompleterType.Deferred, CompilerType.Interpret )]
    public async Task UsingExpression_ShouldExecuteAsyncExpression_WithInnerUsing( CompleterType completer, CompilerType compiler )
    {
        // Arrange
        var resource = new TestDisposableResource();
        var disposableExpression = Constant( resource, typeof( TestDisposableResource ) );

        var bodyExpression = BlockAsync(
            Using(
                disposableExpression,
                Await( AsyncHelper.Completer( Constant( completer ), Constant( 10 ) ) )
            )
        );

        // Act
        var lambda = Lambda<Func<Task<int>>>( bodyExpression );
        var compiledLambda = lambda.Compile( compiler );

        var result = await compiledLambda();

        // Assert
        Assert.AreEqual( 10, result );
    }

    [TestMethod]
    public void UsingExpression_ShouldThrowArgumentException_WhenNonDisposableUsed()
    {
        // Arrange
        var nonDisposableExpression = Constant( "non-disposable string" );

        // Act
        Assert.ThrowsExactly<ArgumentException>( () => Using( nonDisposableExpression, Empty() ) );

        // Assert: Expect an ArgumentException due to non-disposable resource
        // The constructor should throw the exception, no need for further assertions
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void UsingExpression_ShouldDisposeResource_EvenIfExceptionThrown( CompilerType compiler )
    {
        // Arrange
        var resource = new TestDisposableResource();
        var disposableExpression = Constant( resource, typeof( TestDisposableResource ) );

        var bodyExpression = Throw( New( typeof( Exception ) ) );

        // Act
        var usingExpression = Using( disposableExpression, bodyExpression );

        var lambda = Lambda<Action>( usingExpression );
        var compiledLambda = lambda.Compile( compiler );

        // Assert: Execute the expression and catch the exception, check if the resource was disposed
        try
        {
            compiledLambda();
        }
        catch ( Exception )
        {
            // Expected exception
        }

        Assert.IsTrue( resource.IsDisposed, "Resource should be disposed even if an exception is thrown." );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void UsingExpression_ShouldDispose_WhenDisposeIsExplicit( CompilerType compiler )
    {
        var resource = new ExplicitResource();

        Lambda<Func<int>>( Using( Variable( typeof( ExplicitResource ) ), Constant( resource ), Constant( 5 ) ) ).Compile( compiler )();

        Assert.IsTrue( resource.IsDisposed );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void UsingExpression_ShouldDisposeStruct_InPlace( CompilerType compiler )
    {
        var log = new List<string>();
        var variable = Variable( typeof( StructResource ) );

        var body = Assign( Field( variable, nameof( StructResource.Uses ) ), Constant( 3 ) );

        Lambda<Func<int>>( Using( variable, Constant( new StructResource( log ) ), body ) ).Compile( compiler )();

        Assert.AreEqual( "disposed after 3", log.Single() );
    }
}
