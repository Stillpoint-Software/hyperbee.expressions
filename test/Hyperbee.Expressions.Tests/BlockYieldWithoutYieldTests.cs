using System.Linq.Expressions;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

[TestClass]
public class BlockYieldWithoutYieldTests
{
    private const string Message = "An enumerable block needs at least one YieldReturn that has a value.";

    public static IEnumerable<object[]> WithoutYield()
    {
        yield return ["a value", BlockEnumerable( Constant( 7 ) )];
        yield return ["only a break", BlockEnumerable( YieldBreak() )];
        yield return ["a variable", BlockEnumerable( [Variable( typeof( int ), "x" )], Constant( 7 ) )];
        yield return ["a yield in a nested block", BlockEnumerable( BlockEnumerable( YieldReturn( Constant( 1 ) ) ), Constant( 7 ) )];
        yield return ["a yield in a condition's place", BlockEnumerable( IfThen( Constant( true ), Constant( 7 ) ) )];
    }

    [TestMethod]
    [DynamicData( nameof( WithoutYield ) )]
    public void Block_ShouldSayWhatIsMissing( string name, EnumerableBlockExpression block )
    {
        Assert.AreEqual( Message, Assert.ThrowsExactly<InvalidOperationException>( () => _ = block.Type, name ).Message );
        Assert.AreEqual( Message, Assert.ThrowsExactly<InvalidOperationException>( () => block.Reduce(), name ).Message );
        Assert.AreEqual( Message, Assert.ThrowsExactly<InvalidOperationException>( () => Lambda( block ), name ).Message );
    }

    [TestMethod]
    [DynamicData( nameof( WithoutYield ) )]
    public void Block_ShouldStillReportNoElementType( string name, EnumerableBlockExpression block )
        => Assert.AreEqual( typeof( void ), block.EnumerableType, name );

    [TestMethod]
    public void Block_ShouldHaveAType_WithAYieldThatNeverRuns()
    {
        var block = BlockEnumerable( YieldBreak(), YieldReturn( Constant( 1 ) ) );

        Assert.AreEqual( typeof( IEnumerable<int> ), block.Type );
        Assert.IsEmpty( Lambda<Func<IEnumerable<int>>>( block ).Compile()().ToArray() );
    }

    [TestMethod]
    public void LoweringFailure_ShouldNameTheEnumerableBlock()
    {
        // A span can't be kept across a yield

        var span = Variable( typeof( ReadOnlySpan<char> ), "span" );
        var block = BlockEnumerable( [span], Assign( span, Default( span.Type ) ), YieldReturn( Constant( 1 ) ), Property( span, "Length" ) );
        var error = Assert.ThrowsExactly<InvalidOperationException>( () => block.Reduce() );

        Assert.AreEqual( "Unable to lower EnumerableBlockExpression.", error.Message );
    }
}
