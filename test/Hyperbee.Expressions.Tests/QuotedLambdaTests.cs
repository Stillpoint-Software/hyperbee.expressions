using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.CompilerServices;
using Hyperbee.Expressions.CompilerServices.Lowering;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;
using static Hyperbee.Expressions.Lab.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// A compiler does not reduce what is in a quoted lambda. It visits the children of an
/// expression there, so an expression that declares variables has to show that it does.
/// </summary>
[TestClass]
public class QuotedLambdaTests
{
    private static readonly Dictionary<string, (Func<Expression> Build, int Expected)> Cases = new()
    {
        ["ForEach"] = (() => Sum( ( i, s ) => ForEach( Numbers, i, AddAssign( s, i ) ) ), 6),
        ["ForEach, body does not read the element"] = (() => Sum( ( i, s ) => ForEach( Numbers, i, AddAssign( s, Constant( 1 ) ) ) ), 3),
        ["ForEach, nested with one variable object"] = (() => Sum( ( i, s ) => ForEach( Numbers, i, Block( ForEach( Numbers, i, AddAssign( s, i ) ), AddAssign( s, i ) ) ) ), 24),
        ["For"] = (() => Sum( ( i, s ) => For( [i], Assign( i, Constant( 0 ) ), LessThan( i, Constant( 4 ) ), PostIncrementAssign( i ), AddAssign( s, i ) ) ), 6),
        ["While"] = (() => Sum( ( i, s ) => Block( [i], Assign( i, Constant( 0 ) ), While( LessThan( PreIncrementAssign( i ), Constant( 4 ) ), AddAssign( s, i ) ) ) ), 6),
        ["Using"] = (() =>
        {
            var stream = Variable( typeof( MemoryStream ), "stream" );
            return Using( stream, New( typeof( MemoryStream ).GetConstructor( [typeof( int )] )!, Constant( 6 ) ), Property( stream, nameof( MemoryStream.Capacity ) ) );
        }, 6),
        ["Using, no variable"] = (() => Using( New( typeof( MemoryStream ) ), Constant( 6 ) ), 6),
        ["Map"] = (() => Total( Map( Numbers, x => Add( x, Constant( 1 ) ) ) ), 9),
        ["Map, body does not read the item"] = (() => Total( Map( Numbers, _ => Constant( 1 ) ) ), 3),
        ["Map, index and source"] = (() => Total( Map( Numbers, ( x, i, source ) => Add( x, Add( i, ArrayLength( source ) ) ) ) ), 18),
        ["Reduce"] = (() => Reduce( Numbers, Constant( 1 ), ( sum, x ) => Add( sum, x ) ), 7),
        ["Reduce, index and source"] = (() => Reduce( Numbers, Constant( 1 ), ( sum, x, i, source ) => Add( sum, Add( x, Add( i, ArrayLength( source ) ) ) ) ), 19),
        ["StringFormat"] = (() => Property( StringFormat( Constant( "{0}" ), Constant( 123 ) ), "Length" ), 3),
        ["Debug"] = (() => Block( Debug( ( int _ ) => { }, Constant( 1 ) ), Constant( 6 ) ), 6),
        ["BlockAsync"] = (() => Result( BlockAsync( Pause(), Constant( 6 ) ) ), 6),
        ["BlockAsync, variable"] = (() =>
        {
            var x = Variable( typeof( int ), "x" );
            return Result( BlockAsync( [x], Assign( x, Constant( 6 ) ), Pause(), x ) );
        }, 6),
        ["BlockAsync, loop"] = (() => Result( BlockAsync( Sum( ( i, s ) => ForEach( Numbers, i, Block( Pause(), AddAssign( s, i ) ) ) ) ) ), 6),
        ["BlockEnumerable, variable"] = (() =>
        {
            var x = Variable( typeof( int ), "x" );
            return Total( BlockEnumerable( [x], Assign( x, Constant( 6 ) ), YieldReturn( x ) ) );
        }, 6)
    };

    public static IEnumerable<object[]> Data =>
        from name in Cases.Keys
        from compiler in Enum.GetValues<CompilerType>()
        select new object[] { name, compiler };

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public void Quote_ShouldKeepTheExpression( string name, CompilerType compiler )
    {
        var (build, expected) = Cases[name];

        Assert.AreEqual( expected, Run( Quoted( build() ), compiler ) );
    }

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public void Quote_ShouldKeepTheExpression_WhenItSharesAVariable( string name, CompilerType compiler )
    {
        HyperbeeCompilerVersion.SkipBefore( "1.7.11", compiler, "a quoted lambda cannot read a variable from around it." );

        var (build, expected) = Cases[name];
        var outer = Variable( typeof( int ), "outer" );

        // The variable is captured, so the quoted tree is rewritten to read it

        var body = Block( [outer], Assign( outer, Constant( 100 ) ), Quoted( Add( outer, build() ) ) );

        Assert.AreEqual( 100 + expected, Run( body, compiler ) );
    }

    // The visitors of the libraries know the variables of a nested block already, so they
    // do not take the block that shows them for a second declaration

    [TestMethod]
    public void ClosureRewriter_ShouldShareAVariable_ThatANestedBlockDeclares()
    {
        var x = Variable( typeof( int ), "x" );
        var inner = BlockAsync( Pause(), PreIncrementAssign( x ) );
        var lambda = Lambda<Func<Task<int>>>( BlockAsync( [x], Assign( x, Constant( 5 ) ), Await( inner ), x ) );

        var rewritten = (AsyncBlockExpression) CoroutineClosureRewriter.Rewrite( lambda ).Body;

        Assert.AreEqual( typeof( StrongBox<int> ), rewritten.Variables.Single().Type );
    }

    [TestMethod]
    public void VariableRewriter_ShouldKeepTheVariablesOfANestedBlock()
    {
        var (x, y) = (Variable( typeof( int ), "x" ), Variable( typeof( int ), "y" ));
        var nested = BlockAsync( [x], Assign( x, y ), Pause(), x );

        // Both variables are declared around the block again, so y is replaced in it and x is not

        var scope = Block( [y], Assign( y, Constant( 1 ) ), Await( nested ) );
        var rewritten = VariableRewriter.Rewrite( [x, y], [scope], node => node is AwaitExpression, _ => false );
        var await = (AwaitExpression) ((BlockExpression) rewritten[0]).Expressions[1];
        var block = (AsyncBlockExpression) await.Target;

        Assert.AreNotSame( nested, block );
        Assert.AreSame( x, block.Variables.Single() );
    }

    private static int Run( Expression body, CompilerType compiler ) => Lambda<Func<int>>( body ).Compile( compiler )();

    private static Expression Quoted( Expression body ) =>
        Call( typeof( QuotedLambdaTests ), nameof( CompileAndRun ), null, Quote( Lambda<Func<int>>( body ) ) );

    public static int CompileAndRun( Expression<Func<int>> expression ) => expression.Compile()();

    private static Expression Numbers => Constant( new[] { 1, 2, 3 } );

    private static Expression Pause() => Await( Call( typeof( Task ), nameof( Task.Delay ), null, Constant( 1 ) ) );

    private static Expression Result( Expression task ) => Property( task, "Result" );

    private static Expression Total( Expression items ) => Call( typeof( Enumerable ), nameof( Enumerable.Sum ), null, items );

    private static Expression Sum( Func<ParameterExpression, ParameterExpression, Expression> loop )
    {
        var (i, s) = (Variable( typeof( int ), "i" ), Variable( typeof( int ), "s" ));
        return Block( [s], Assign( s, Constant( 0 ) ), loop( i, s ), s );
    }
}
