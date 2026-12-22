using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.Compiler;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// HyperbeeCompiler emits a block's body into the state machine's own method, which has no
/// closure. A block that shares a variable with a lambda, or with a block around or inside it,
/// has to run as a delegate instead.
/// </summary>
[TestClass]
public class SharedVariableCompilerTests
{
    private static readonly ParameterExpression X = Variable( typeof( int ), "x" );
    private static readonly ParameterExpression Item = Parameter( typeof( int ), "item" );

    private static readonly Dictionary<string, (Expression Body, string Expected)> Cases = new()
    {
        ["lambda reads a variable of the block"] = (BlockAsync( [X], Set( 2 ), Wait(), Count( GreaterThan( Item, X ) ) ), "2"),
        ["lambda writes a variable of the block"] = (BlockAsync( [X], Set( 0 ), Wait(), Each( AddAssign( X, Item ) ), X ), "10"),
        ["lambda reads a variable around the block"] = (Block( [X], Set( 2 ), BlockAsync( Wait(), Count( GreaterThan( Item, X ) ) ) ), "2"),
        ["lambda writes a variable around the block"] = (Block( [X], Set( 0 ), BlockAsync( Wait(), Each( AddAssign( X, Item ) ), X ) ), "10"),
        ["lambda reads a variable of an inner block"] = (BlockAsync( Wait(), Block( [X], Set( 2 ), Count( GreaterThan( Item, X ) ) ) ), "2"),
        ["lambda in a nested block"] = (BlockAsync( [X], Set( 2 ), Await( BlockAsync( Wait(), Count( GreaterThan( Item, X ) ) ) ) ), "2"),
        ["lambda in a lambda"] = (BlockAsync( [X], Set( 2 ), Wait(), Count( Equal( Count( GreaterThan( X, Constant( 1 ) ) ), Constant( 4 ) ) ) ), "4"),
        ["lambda shares nothing"] = (BlockAsync( Wait(), Count( GreaterThan( Item, Constant( 2 ) ) ) ), "2"),
        ["nested block reads"] = (BlockAsync( [X], Set( 5 ), Await( BlockAsync( Wait(), X ) ) ), "5"),
        ["nested block writes"] = (BlockAsync( [X], Set( 5 ), Await( BlockAsync( Wait(), Set( 6 ) ) ), X ), "6"),
        ["nested block reads around both"] = (Block( [X], Set( 5 ), BlockAsync( Wait(), Add( X, Await( BlockAsync( Wait(), X ) ) ) ) ), "10"),
        ["nothing to await"] = (BlockAsync( Constant( 7 ) ), "7"),
        ["enumerable, lambda reads"] = (BlockEnumerable( [X], Set( 2 ), YieldReturn( Count( GreaterThan( Item, X ) ) ), YieldReturn( X ) ), "2,2"),
        ["enumerable, lambda reads around the block"] = (Block( [X], Set( 2 ), BlockEnumerable( YieldReturn( Count( GreaterThan( Item, X ) ) ) ) ), "2"),
        ["runtime variables"] = (BlockAsync( [X], Set( 1 ), Wait(), Hook(), X ), "100"),
        ["runtime variables around the block"] = (Block( [X], Set( 1 ), BlockAsync( Wait(), Hook(), X ) ), "100"),
        ["runtime variables in a nested block"] = (BlockAsync( [X], Set( 1 ), Await( BlockAsync( Wait(), Hook(), Constant( 0 ) ) ), X ), "100"),
        ["enumerable, runtime variables"] = (BlockEnumerable( [X], Set( 1 ), Hook(), YieldReturn( X ) ), "100")
    };

    public static IEnumerable<object[]> CaseNames => Cases.Keys.Select( name => new object[] { name } );

    [TestMethod]
    [DynamicData( nameof( CaseNames ) )]
    public async Task Block_ShouldShareItsVariables( string name )
    {
        var (body, expected) = Cases[name];

        Assert.AreEqual( expected, await Run( Lambda( body ).Compile() ), "System compiler" );
        Assert.AreEqual( expected, await Run( HyperbeeCompiler.Compile( Lambda( body ) ) ), "Hyperbee compiler" );

        // Reducing is cached, so a tree that only the Hyperbee compiler has seen is checked too.

        var fresh = new Copier().Visit( body );
        Assert.AreEqual( expected, await Run( HyperbeeCompiler.Compile( Lambda( fresh ) ) ), "Hyperbee compiler, first" );
    }

    private static async Task<string> Run( Delegate run )
    {
        return run.DynamicInvoke() switch
        {
            Task<int> task => (await task).ToString(),
            IEnumerable<int> items => string.Join( ",", items ),
            var other => other?.ToString()
        };
    }

    private static BinaryExpression Set( int value ) => Assign( X, Constant( value ) );

    private static Expression Wait() => Await( Constant( Task.Delay( 1 ), typeof( Task ) ) );

    private static Expression Count( Expression body ) =>
        Call( typeof( Enumerable ), nameof( Enumerable.Count ), [typeof( int )], Constant( new[] { 1, 2, 3, 4 } ), Lambda<Func<int, bool>>( body, Item ) );

    private static Expression Each( Expression body ) =>
        Call( typeof( Array ), nameof( Array.ForEach ), [typeof( int )], Constant( new[] { 1, 2, 3, 4 } ), Lambda<Action<int>>( body, Item ) );

    private static Expression Hook() =>
        Invoke( Constant( (Action<IRuntimeVariables>) (variables => variables[0] = 100) ), RuntimeVariables( X ) );

    // Rebuilds each block, so none carries a state machine from an earlier compile.
    private sealed class Copier : ExpressionVisitor
    {
        protected override Expression VisitExtension( Expression node )
        {
            return node switch
            {
                AsyncBlockExpression block => BlockAsync( block.Variables, Visit( block.Expressions ) ),
                EnumerableBlockExpression block => BlockEnumerable( block.Variables, Visit( block.Expressions ) ),
                _ => base.VisitExtension( node )
            };
        }
    }
}
