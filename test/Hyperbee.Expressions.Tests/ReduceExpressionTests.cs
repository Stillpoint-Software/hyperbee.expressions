using System.Linq.Expressions;
using Hyperbee.Expressions.Tests.TestSupport;

using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.Lab.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

[TestClass]
public class ReduceExpressionTests
{
    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Interpret )]
    [DataRow( CompilerType.Hyperbee )]
    public void Reduce_ShouldEvaluateTheCollectionOnce_WhenTheBodyUsesTheSource( CompilerType compiler )
    {
        var count = 0;
        Func<List<int>> create = () =>
        {
            count++;
            return [1, 2, 3];
        };

        var items = Invoke( Constant( create ) );
        var body = Reduce( items, Constant( 0 ), ( sum, item, index, source ) => Add( sum, Property( source, "Count" ) ) );

        Lambda<Func<object>>( Convert( body, typeof( object ) ) ).Compile( compiler )();

        Assert.AreEqual( 1, count );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ReduceExpressionTests_ShouldAddList( CompilerType compiler )
    {
        // Arrange
        var list = Constant( new List<int> { 1, 2, 3, 4 } );
        var seed = Constant( 0 );

        // 1 + 2 + 3 + 4 = 10
        var body = Reduce( list, seed, Add );

        // Act
        var lambda = Lambda<Func<int>>( body );
        var compiledLambda = lambda.Compile( compiler );

        var result = compiledLambda();

        // Assert
        Assert.AreEqual( 10, result );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ReduceExpressionTests_ShouldAddIndicesAndValues( CompilerType compiler )
    {
        // Arrange
        var list = Constant( new List<int> { 1, 2, 3, 4 } );
        var seed = Constant( 0 );

        // 0 + (0 + 1) + (1 + 2) + (2 + 3) + (3 + 4) = 16
        var body = Reduce( list, seed, ( acc, item, index ) => Add( acc, Add( index, item ) ) );

        // Act
        var lambda = Lambda<Func<int>>( body );
        var compiledLambda = lambda.Compile( compiler );

        var result = compiledLambda();

        // Assert
        Assert.AreEqual( 16, result );
    }

    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void ReduceExpressionTests_ShouldAddIndices( CompilerType compiler )
    {
        // Arrange
        var list = Constant( new List<int> { 1, 2, 3, 4 } );
        var seed = Constant( 0 );

        var body = Reduce( list, seed, ( acc, item, index, source ) =>
        {
            var size = Property( source, "Count" );

            // 0 +
            // ((0 * 4) + 1) +
            // ((1 * 4) + 2) +
            // ((2 * 4) + 3) +
            // ((3 * 4) + 4) = 34
            return Add( Add( acc, Multiply( index, size ) ), item );
        } );

        // Act
        var lambda = Lambda<Func<int>>( body );
        var compiledLambda = lambda.Compile( compiler );

        var result = compiledLambda();

        // Assert
        Assert.AreEqual( 34, result );
    }


    [TestMethod]
    [DataRow( CompilerType.Fast )]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    [DataRow( CompilerType.Interpret )]
    public void MapExpressionTests_ShouldAddIndices( CompilerType compiler )
    {
        var list = Constant( new List<double> { 1D, 2D, 3D, 4D } );

        var body = Map(
            list,
            ( item, index ) => Power( item, Convert( index, typeof( double ) ) )
        );

        // Act
        var lambda = Lambda<Func<List<double>>>( body );
        var compiledLambda = lambda.Compile( compiler );

        var result = compiledLambda();

        // Assert
        Assert.AreEqual( Math.Pow( 1, 0 ), result[0] );
        Assert.AreEqual( Math.Pow( 2, 1 ), result[1] );
        Assert.AreEqual( Math.Pow( 3, 2 ), result[2] );
        Assert.AreEqual( Math.Pow( 4, 3 ), result[3] );
    }
}
