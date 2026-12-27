using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

[TestClass]
public class ForExpressionTests
{

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForExpression_ShouldLoopCorrectly( CompilerType compiler )
    {
        // Arrange
        var counter = Variable( typeof( int ), "counter" );
        var counterInit = Assign( counter, Constant( 0 ) );

        var condition = LessThan( counter, Constant( 5 ) );
        var iteration = PostIncrementAssign( counter );

        var writeLineMethod = typeof( Console ).GetMethod( "WriteLine", [typeof( int )] );
        var body = Call( writeLineMethod!, counter );

        var forExpr = For( counterInit, condition, iteration, body );

        // Wrap in a block to capture the counter value
        var block = Block(
            [counter],
            forExpr,
            counter // Return counter
        );

        // Act
        var lambda = Lambda<Func<int>>( block );
        var compiledLambda = lambda.Compile( compiler );

        var result = compiledLambda();

        // Assert
        Assert.AreEqual( 5, result, "Counter should be 5 after the loop finishes." );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForExpression_ShouldSupportCustomBreak( CompilerType compiler )
    {
        // Arrange
        var writeLine = typeof( Console ).GetMethod( "WriteLine", [typeof( int )] )!;

        var counter = Variable( typeof( int ), "counter" );
        var counterInit = Assign( counter, Constant( 0 ) );

        var condition = LessThan( counter, Constant( 10 ) );
        var iteration = PostIncrementAssign( counter );

        var forExpr = For( counterInit, condition, iteration, ( breakLabel, _ ) =>
            IfThenElse(
                Equal( counter, Constant( 5 ) ),
                Break( breakLabel ), // break when counter == 5
                Call( writeLine, counter )
        ) );

        var block = Block(
            [counter],
            forExpr,
            counter
        );

        // Act
        var lambda = Lambda<Func<int>>( block );
        var compiledLambda = lambda.Compile( compiler );

        var result = compiledLambda();

        // Assert
        Assert.AreEqual( 5, result, "Loop should break when counter reaches 5." );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForExpression_ShouldIterateOverCollection_WithYields( CompilerType compiler )
    {
        // Arrange
        var counter = Variable( typeof( int ), "counter" );

        var forEachExpr = BlockEnumerable(
            [counter],
            For(
                Assign( counter, Constant( 0 ) ),
                LessThan( counter, Constant( 5 ) ),
                PostIncrementAssign( counter ),
                YieldReturn( counter )
            )
        );

        // Act
        var lambda = Lambda<Func<IEnumerable<int>>>( forEachExpr );
        var compiledLambda = lambda.Compile( compiler );

        var results = compiledLambda().ToArray();

        // Assert:
        Assert.HasCount( 5, results );
        Assert.AreEqual( 0, results[0] );
        Assert.AreEqual( 1, results[1] );
        Assert.AreEqual( 2, results[2] );
        Assert.AreEqual( 3, results[3] );
        Assert.AreEqual( 4, results[4] );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForExpression_ShouldRunIteration_WhenBodyContinues( CompilerType compiler )
    {
        // Arrange: sum the odd numbers below 10, skipping evens with continue.
        // The guard stops a loop whose continue skips the iteration step.
        var counter = Variable( typeof( int ), "counter" );
        var sum = Variable( typeof( int ), "sum" );
        var guard = Variable( typeof( int ), "guard" );

        var forExpr = For(
            Assign( counter, Constant( 0 ) ),
            LessThan( counter, Constant( 10 ) ),
            PostIncrementAssign( counter ),
            ( breakLabel, continueLabel ) => Block(
                PostIncrementAssign( guard ),
                IfThen( GreaterThan( guard, Constant( 100 ) ), Break( breakLabel ) ),
                IfThen( Equal( Modulo( counter, Constant( 2 ) ), Constant( 0 ) ), Continue( continueLabel ) ),
                AddAssign( sum, counter )
            )
        );

        var block = Block(
            [counter, sum, guard],
            Assign( sum, Constant( 0 ) ),
            Assign( guard, Constant( 0 ) ),
            forExpr,
            sum
        );

        // Act
        var lambda = Lambda<Func<int>>( block );
        var compiledLambda = lambda.Compile( compiler );

        var result = compiledLambda();

        // Assert
        Assert.AreEqual( 25, result, "Continue should run the iteration step before the next test." );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ForExpression_ShouldRunIteration_WhenBodyContinues_WithYields( CompilerType compiler )
    {
        // Arrange: yield the odd numbers below 5, skipping evens with continue.
        var counter = Variable( typeof( int ), "counter" );
        var guard = Variable( typeof( int ), "guard" );

        var enumerable = BlockEnumerable(
            [counter, guard],
            Assign( guard, Constant( 0 ) ),
            For(
                Assign( counter, Constant( 0 ) ),
                LessThan( counter, Constant( 5 ) ),
                PostIncrementAssign( counter ),
                ( breakLabel, continueLabel ) => Block(
                    PostIncrementAssign( guard ),
                    IfThen( GreaterThan( guard, Constant( 100 ) ), Break( breakLabel ) ),
                    IfThen( Equal( Modulo( counter, Constant( 2 ) ), Constant( 0 ) ), Continue( continueLabel ) ),
                    YieldReturn( counter )
                )
            )
        );

        // Act
        var lambda = Lambda<Func<IEnumerable<int>>>( enumerable );
        var compiledLambda = lambda.Compile( compiler );

        var results = compiledLambda().ToArray();

        // Assert
        CollectionAssert.AreEqual( new[] { 1, 3 }, results );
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
    public async Task ForExpression_ShouldRunIteration_WhenBodyContinues_WithAwait( CompleterType completer, CompilerType compiler )
    {
        // Arrange: sum the odd numbers below 10 inside an async block, awaiting before continue.
        var counter = Variable( typeof( int ), "counter" );
        var sum = Variable( typeof( int ), "sum" );
        var guard = Variable( typeof( int ), "guard" );

        var block = BlockAsync(
            [counter, sum, guard],
            Assign( sum, Constant( 0 ) ),
            Assign( guard, Constant( 0 ) ),
            For(
                Assign( counter, Constant( 0 ) ),
                LessThan( counter, Constant( 10 ) ),
                PostIncrementAssign( counter ),
                ( breakLabel, continueLabel ) => Block(
                    PostIncrementAssign( guard ),
                    IfThen( GreaterThan( guard, Constant( 100 ) ), Break( breakLabel ) ),
                    Await( AsyncHelper.Completer( Constant( completer ), Constant( 1 ) ) ),
                    IfThen( Equal( Modulo( counter, Constant( 2 ) ), Constant( 0 ) ), Continue( continueLabel ) ),
                    AddAssign( sum, counter )
                )
            ),
            sum
        );

        // Act
        var lambda = Lambda<Func<Task<int>>>( block );
        var compiledLambda = lambda.Compile( compiler );

        var result = await compiledLambda();

        // Assert
        Assert.AreEqual( 25, result, "Continue should run the iteration step before the next test." );
    }
}
