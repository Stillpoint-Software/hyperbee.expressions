using System.Linq.Expressions;
using Hyperbee.Expressions.Visitors;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices.Lowering;

/// <summary>
/// Gives each declaration of a variable in a coroutine block a variable of its own.
/// </summary>
/// <remarks>
/// A block or a catch may declare a variable object that is already declared around it, and
/// the inner one hides the outer. Lowering keeps every variable in one field per object, where
/// the two would overwrite each other, so a repeated declaration gets a new object.
/// </remarks>
internal sealed class VariableRewriter : ExpressionVisitor, ITracksDeclarations
{
    private readonly ExpressionMatcher _matcher;
    private readonly HashSet<ParameterExpression> _declared;
    private readonly Func<ParameterExpression, bool> _isEnclosing;

    // What a variable is replaced with where the visitor is. One that is hidden by a
    // declaration that keeps its object maps to itself.

    private readonly Dictionary<ParameterExpression, ParameterExpression> _replacements = [];

    private VariableRewriter( HashSet<ParameterExpression> declared, Func<Expression, bool> isLowered, Func<ParameterExpression, bool> isEnclosing )
    {
        _matcher = new ExpressionMatcher( isLowered );
        _declared = declared;
        _isEnclosing = isEnclosing;
    }

    /// <summary>
    /// Rewrites the expressions of a block.
    /// </summary>
    /// <param name="variables">The block's variables.</param>
    /// <param name="expressions">The block's expressions.</param>
    /// <param name="isLowered">Matches the expressions that cause what contains them to be lowered.</param>
    /// <param name="isEnclosing">Tells if a variable belongs to a coroutine around the block.</param>
    public static Expression[] Rewrite(
        ParameterExpression[] variables,
        Expression[] expressions,
        Func<Expression, bool> isLowered,
        Func<ParameterExpression, bool> isEnclosing )
    {
        // A variable that the block uses from around it counts as declared, so that a declaration
        // of the same object inside the block does not take its place.

        var declared = FreeVariableScanner.Find( variables, expressions, out _ );
        declared.UnionWith( variables );

        return Array.ConvertAll( expressions, new VariableRewriter( declared, isLowered, isEnclosing ).Visit );
    }

    public override Expression Visit( Expression node )
    {
        // What is not lowered keeps its declarations, so it changes only to use a variable that
        // was replaced. An extension may not survive being rebuilt.

        return node == null || _replacements.Count == 0 && !_matcher.HasMatch( node ) ? node : base.Visit( node );
    }

    protected override Expression VisitParameter( ParameterExpression node )
    {
        return _replacements.TryGetValue( node, out var replacement ) ? replacement : node;
    }

    protected override Expression VisitBlock( BlockExpression node )
    {
        if ( node.Variables.Count == 0 )
            return base.VisitBlock( node );

        return Declare( node.Variables, true, () => base.VisitBlock( node ) );
    }

    protected override CatchBlock VisitCatchBlock( CatchBlock node )
    {
        return node.Variable == null
            ? base.VisitCatchBlock( node )
            : Declare( [node.Variable], true, () => base.VisitCatchBlock( node ) );
    }

    // A lambda and a nested coroutine have variables apart from the block's, so theirs keep
    // their objects. The visitor only has to see that they hide the ones around them.

    protected override Expression VisitLambda<T>( Expression<T> node )
    {
        return Declare( node.Parameters, false, () => base.VisitLambda( node ) );
    }

    protected override Expression VisitExtension( Expression node )
    {
        return node switch
        {
            AsyncBlockExpression block => Declare( block.Variables, false, () => base.VisitExtension( node ) ),
            EnumerableBlockExpression block => Declare( block.Variables, false, () => base.VisitExtension( node ) ),
            _ when ExtensionReducer.CanReduce( node ) => Visit( node.Reduce() ),
            _ => base.VisitExtension( node )
        };
    }

    private T Declare<T>( IReadOnlyList<ParameterExpression> variables, bool rename, Func<T> visit )
    {
        var previous = new ParameterExpression[variables.Count];

        for ( var index = 0; index < variables.Count; index++ )
        {
            var variable = variables[index];
            _replacements.TryGetValue( variable, out previous[index] );

            if ( rename && (!_declared.Add( variable ) || _isEnclosing( variable )) )
                _replacements[variable] = Variable( variable.Type, variable.Name );
            else if ( previous[index] != null )
                _replacements[variable] = variable;
        }

        var result = visit();

        for ( var index = variables.Count - 1; index >= 0; index-- )
        {
            if ( previous[index] != null )
                _replacements[variables[index]] = previous[index];
            else
                _replacements.Remove( variables[index] );
        }

        return result;
    }
}
