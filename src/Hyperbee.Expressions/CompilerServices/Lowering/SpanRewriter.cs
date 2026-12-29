using System.Linq.Expressions;
using Hyperbee.Expressions.Visitors;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices.Lowering;

/// <summary>
/// Keeps a variable of a type such as <see cref="ReadOnlySpan{T}"/> out of the state machine.
/// </summary>
/// <remarks>
/// Lowering keeps the variables of a block in fields, and no field can hold a span. So the
/// statements that use the variable get a block of their own that declares it. Nothing suspends
/// in that block, which lowering then leaves alone. When something does suspend there, the variable
/// stays where it is and becomes a local of the state machine, which <see cref="SpanFlow"/> checks.
/// </remarks>
internal sealed class SpanRewriter : DeepVisitor, ITracksDeclarations
{
    private readonly ExpressionMatcher _matcher;

    private SpanRewriter( Func<Expression, bool> isLowered ) => _matcher = new ExpressionMatcher( isLowered );

    /// <summary>
    /// Rewrites the expressions of a block.
    /// </summary>
    /// <param name="variables">The block's variables. The ones returned have only the spans that something suspends between the uses of.</param>
    /// <param name="expressions">The block's expressions, with every extension that is lowered reduced.</param>
    /// <param name="isLowered">Matches the expressions that cause what contains them to be lowered.</param>
    public static (ParameterExpression[] Variables, Expression[] Expressions) Rewrite(
        ParameterExpression[] variables,
        Expression[] expressions,
        Func<Expression, bool> isLowered )
    {
        var rewriter = new SpanRewriter( isLowered );

        return rewriter.Narrow( variables, Array.ConvertAll( expressions, rewriter.Visit ) );
    }

    public override Expression Visit( Expression node ) => node == null || !_matcher.HasMatch( node ) ? node : base.Visit( node );

    protected override Expression VisitLambda<T>( Expression<T> node ) => node;

    // A nested coroutine is lowered on its own

    protected override Expression VisitExtension( Expression node ) =>
        node is AsyncBlockExpression or EnumerableBlockExpression ? node : base.VisitExtension( node );

    protected override Expression VisitBlock( BlockExpression node )
    {
        var visited = (BlockExpression) base.VisitBlock( node );

        if ( !visited.Variables.Any( variable => variable.Type.IsByRefLike ) )
            return visited;

        var (variables, expressions) = Narrow( [.. visited.Variables], [.. visited.Expressions] );

        return Block( node.Type, variables, expressions );
    }

    private (ParameterExpression[] Variables, Expression[] Expressions) Narrow( ParameterExpression[] variables, Expression[] expressions )
    {
        var kept = new List<ParameterExpression>( variables.Length );

        foreach ( var variable in variables )
        {
            if ( !variable.Type.IsByRefLike )
            {
                kept.Add( variable );
                continue;
            }

            var uses = new ExpressionMatcher( node => node == variable || node is LambdaExpression && IsCapture( node, variable ) );
            var first = Array.FindIndex( expressions, uses.HasMatch );

            if ( first < 0 )
                continue;

            var end = Array.FindLastIndex( expressions, uses.HasMatch ) + 1;
            var scope = expressions[first..end];

            if ( scope.Any( _matcher.HasMatch ) )
            {
                if ( scope.Any( new ExpressionMatcher( node => IsCapture( node, variable ) ).HasMatch ) )
                    throw new LoweringException( $"The variable '{variable.Name}' of type {variable.Type} can't be used in a lambda or a nested async or enumerable block." );

                kept.Add( variable );
                continue;
            }

            expressions = [.. expressions[..first], Block( scope[^1].Type, [variable], scope ), .. expressions[end..]];
        }

        return ([.. kept], expressions);
    }

    private static bool IsCapture( Expression node, ParameterExpression variable ) =>
        node is LambdaExpression or ICoroutineBoundary && FreeVariableScanner.Find( [], [node], out _ ).Contains( variable );
}
