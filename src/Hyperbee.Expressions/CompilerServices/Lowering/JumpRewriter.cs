using System.Linq.Expressions;
using Hyperbee.Expressions.Visitors;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices.Lowering;

/// <summary>
/// Rewrites the jumps in a coroutine block into ones that still mean the same after lowering.
/// </summary>
/// <remarks>
/// <para>
/// Lowering splits a block into states and turns a try with a finally into states of its own,
/// so .NET no longer runs the finally when a jump leaves the try, and a label no longer sits
/// where a jump can pass it a value. Two rewrites, made before lowering, take care of both.
/// </para>
/// <para>
/// A value travels in a variable. <c>goto L(value)</c> becomes <c>v = value; goto L</c>, and
/// <c>L(default):</c> becomes <c>v = default; L: v</c>.
/// </para>
/// <para>
/// A jump out of a try with a finally records where it is going and leaves by the end of the
/// try. The finally runs, and the jump is completed after it:
/// </para>
/// <code>
/// pending = 0;
/// try { ... pending = 1; goto exit; ... exit: } finally { ... }
/// if ( pending == 1 ) goto L;
/// </code>
/// <para>
/// Inner tries are rewritten first, so when there is a try around this one the completing jump
/// is itself a jump out of it, and is rewritten in turn. A try that is not lowered is rewritten
/// too, because the System compiler skips its finally when the jump goes backward, as a continue
/// does.
/// </para>
/// </remarks>
internal sealed class JumpRewriter : ExpressionVisitor
{
    private readonly Func<Expression, bool> _isRelevant;
    private readonly HashSet<LabelTarget> _labels;

    // For each label that takes a value, the label without one and the variable that carries it.
    private readonly Dictionary<LabelTarget, (LabelTarget Label, ParameterExpression Value)> _carriers = [];

    private JumpRewriter( Func<Expression, bool> isRelevant, HashSet<LabelTarget> labels )
    {
        _isRelevant = isRelevant;
        _labels = labels;
    }

    /// <summary>
    /// Rewrites the expressions of a block.
    /// </summary>
    /// <param name="variables">The block's variables. The ones returned add any the rewrite needs.</param>
    /// <param name="expressions">The block's expressions.</param>
    /// <param name="isLowered">Matches the expressions that cause what contains them to be lowered.</param>
    public static (ParameterExpression[] Variables, Expression[] Expressions) Rewrite(
        ParameterExpression[] variables,
        Expression[] expressions,
        Func<Expression, bool> isLowered )
    {
        // Everything else is left alone. An extension may not survive being rebuilt.

        var matcher = new ExpressionMatcher( node => node is GotoExpression || isLowered( node ) );

        var reducer = new Reducer( matcher.HasMatch );
        var reduced = new Expression[expressions.Length];

        for ( var index = 0; index < expressions.Length; index++ )
            reduced[index] = reducer.Visit( expressions[index] );

        (variables, reduced) = SpanRewriter.Rewrite( variables, reduced, isLowered );
        reduced = CellRewriter.Rewrite( reduced, isLowered );

        var labels = LabelCollector.Collect( matcher.HasMatch, reduced );
        var rewriter = new JumpRewriter( matcher.HasMatch, labels );
        var rewritten = rewriter.VisitStatements( reduced );

        return rewriter._carriers.Count == 0
            ? (variables, rewritten)
            : ([.. variables, .. rewriter._carriers.Values.Select( x => x.Value )], rewritten);
    }

    private Expression[] VisitStatements( IReadOnlyList<Expression> expressions )
    {
        var statements = new List<Expression>( expressions.Count );

        for ( var index = 0; index < expressions.Count; index++ )
        {
            // Placed in the block itself, because a jump cannot enter an expression.

            if ( expressions[index] is LabelExpression label && label.Target.Type != typeof( void ) )
                statements.AddRange( RewriteLabel( label ) );
            else
                statements.Add( Visit( expressions[index] ) );
        }

        return [.. statements];
    }

    private Expression[] RewriteLabel( LabelExpression node )
    {
        var (label, value) = GetCarrier( node.Target );

        return
        [
            Assign( value, Visit( node.DefaultValue ) ?? Default( value.Type ) ),
            Label( label ),
            value
        ];
    }

    private (LabelTarget Label, ParameterExpression Value) GetCarrier( LabelTarget target )
    {
        if ( !_carriers.TryGetValue( target, out var carrier ) )
            _carriers[target] = carrier = (Label( target.Name ), Variable( target.Type, target.Name ));

        return carrier;
    }

    protected override Expression VisitBlock( BlockExpression node )
    {
        for ( var index = 0; index < node.Expressions.Count; index++ )
        {
            if ( node.Expressions[index] is LabelExpression label && label.Target.Type != typeof( void ) )
                return Block( node.Type, node.Variables, VisitStatements( node.Expressions ) );
        }

        return base.VisitBlock( node );
    }

    protected override Expression VisitLabel( LabelExpression node )
    {
        return node.Target.Type == typeof( void )
            ? base.VisitLabel( node )
            : Block( node.Type, RewriteLabel( node ) );
    }

    protected override Expression VisitGoto( GotoExpression node )
    {
        // A label from outside the block is not this block's to rewrite.

        if ( !_labels.Contains( node.Target ) )
            return base.VisitGoto( node );

        var value = Visit( node.Value );

        if ( node.Target.Type == typeof( void ) )
        {
            var jump = Goto( node.Target, node.Type );
            return value == null ? jump : Block( node.Type, value, jump );
        }

        var (label, variable) = GetCarrier( node.Target );

        return Block( node.Type, Assign( variable, value ), Goto( label, node.Type ) );
    }

    protected override Expression VisitLoop( LoopExpression node )
    {
        if ( node.BreakLabel != null && node.BreakLabel.Type != typeof( void ) )
        {
            var (label, value) = GetCarrier( node.BreakLabel );
            return Block( node.Type, Loop( Visit( node.Body ), label, node.ContinueLabel ), value );
        }

        // Without a break label nothing is known to lead past the loop, and the states after it
        // would be dropped along with any label they hold.

        return node.BreakLabel == null && _isRelevant( node )
            ? Loop( Visit( node.Body ), Label( "break" ), node.ContinueLabel )
            : base.VisitLoop( node );
    }

    protected override Expression VisitTry( TryExpression node )
    {
        var visited = (TryExpression) base.VisitTry( node );

        if ( visited.Finally == null )
            return visited;

        var pending = Variable( typeof( int ), "pending" );
        var exits = new List<Exit>();

        var result = node.Type != typeof( void ) ? Variable( node.Type, "result" ) : null;

        var body = RewriteRegion( visited.Body );
        var handlers = new CatchBlock[visited.Handlers.Count];

        for ( var index = 0; index < handlers.Length; index++ )
        {
            var handler = visited.Handlers[index];
            handlers[index] = handler.Update( handler.Variable, handler.Filter, RewriteRegion( handler.Body ) );
        }

        if ( exits.Count == 0 )
            return visited;

        var expressions = new List<Expression>
        {
            Assign( pending, Constant( 0 ) ),
            MakeTry( typeof( void ), body, visited.Finally, null, handlers )
        };

        for ( var index = 0; index < exits.Count; index++ )
            expressions.Add( IfThen( Equal( pending, Constant( index + 1 ) ), exits[index].Jump ) );

        if ( result == null )
            return Block( typeof( void ), [pending], expressions );

        expressions.Add( result );
        return Block( node.Type, [pending, result], expressions );

        Expression RewriteRegion( Expression region )
        {
            var end = Label( "exit" );
            var rewritten = new ExitRewriter( _isRelevant, LabelCollector.Collect( _isRelevant, region ), pending, end, exits, IsLabel ).Visit( region );

            return Block(
                typeof( void ),
                result == null ? rewritten : Assign( result, rewritten ),
                Label( end ) );
        }
    }

    private bool IsLabel( LabelTarget target )
    {
        return _labels.Contains( target ) || _carriers.Values.Any( x => x.Label == target );
    }

    protected override Expression VisitLambda<T>( Expression<T> node ) => node;

    protected override Expression VisitExtension( Expression node )
    {
        return IsCoroutine( node ) || !_isRelevant( node ) ? node : base.VisitExtension( node );
    }

    // A nested coroutine is lowered on its own, and its jumps cannot leave it.
    private static bool IsCoroutine( Expression node ) => node is AsyncBlockExpression or EnumerableBlockExpression;

    /// <summary>
    /// A way out of a try, and the expression that completes it once the finally has run.
    /// </summary>
    private readonly record struct Exit( LabelTarget Target, Expression Jump );

    /// <summary>
    /// Sends each jump out of a region to the end of it. A yield break is one too, since it
    /// leaves the whole block.
    /// </summary>
    private sealed class ExitRewriter(
        Func<Expression, bool> isRelevant,
        HashSet<LabelTarget> inside,
        ParameterExpression pending,
        LabelTarget end,
        List<Exit> exits,
        Func<LabelTarget, bool> isLabel ) : ExpressionVisitor
    {
        protected override Expression VisitGoto( GotoExpression node )
        {
            return inside.Contains( node.Target ) || !isLabel( node.Target )
                ? base.VisitGoto( node )
                : Leave( node.Target, Goto( node.Target ), node.Type );
        }

        protected override Expression VisitExtension( Expression node )
        {
            if ( IsCoroutine( node ) || !isRelevant( node ) )
                return node;

            return node is YieldExpression { IsReturn: false }
                ? Leave( null, node, typeof( void ) )
                : base.VisitExtension( node );
        }

        protected override Expression VisitLambda<T>( Expression<T> node ) => node;

        private Expression Leave( LabelTarget target, Expression jump, Type type )
        {
            var index = exits.FindIndex( x => x.Target == target );

            if ( index < 0 )
            {
                index = exits.Count;
                exits.Add( new Exit( target, jump ) );
            }

            return Block( type, Assign( pending, Constant( index + 1 ) ), Goto( end, type ) );
        }
    }

    /// <summary>
    /// Finds the labels that expressions define.
    /// </summary>
    private sealed class LabelCollector( Func<Expression, bool> isRelevant ) : ExpressionVisitor
    {
        private readonly HashSet<LabelTarget> _defined = [];

        public static HashSet<LabelTarget> Collect( Func<Expression, bool> isRelevant, params Expression[] expressions )
        {
            var collector = new LabelCollector( isRelevant );

            for ( var index = 0; index < expressions.Length; index++ )
                collector.Visit( expressions[index] );

            return collector._defined;
        }

        protected override Expression VisitLabel( LabelExpression node )
        {
            _defined.Add( node.Target );
            return base.VisitLabel( node );
        }

        protected override Expression VisitLoop( LoopExpression node )
        {
            if ( node.BreakLabel != null )
                _defined.Add( node.BreakLabel );

            if ( node.ContinueLabel != null )
                _defined.Add( node.ContinueLabel );

            return base.VisitLoop( node );
        }

        protected override Expression VisitLambda<T>( Expression<T> node ) => node;

        protected override Expression VisitExtension( Expression node )
        {
            return IsCoroutine( node ) || !isRelevant( node ) ? node : base.VisitExtension( node );
        }
    }

    /// <summary>
    /// Reduces the extensions that will be lowered or hold a jump, so that the loops, labels and
    /// tries they stand for can be seen.
    /// </summary>
    private sealed class Reducer( Func<Expression, bool> isRelevant ) : ExpressionVisitor
    {
        protected override Expression VisitExtension( Expression node )
        {
            if ( IsCoroutine( node ) || !isRelevant( node ) )
                return node;

            if ( !ExtensionReducer.CanReduce( node ) )
                return base.VisitExtension( node );

            return Visit( node.Reduce() );
        }

        // Lowering has no fault. It is a finally that runs only after an exception, and so is a
        // handler that throws the exception again.

        protected override Expression VisitTry( TryExpression node )
        {
            return node.Fault != null && isRelevant( node )
                ? TryCatch(
                    Visit( node.Body ),
                    MakeCatchBlock( typeof( Exception ), null, Block( node.Type, Visit( node.Fault ), Rethrow( node.Type ) ), null ) )
                : base.VisitTry( node );
        }

        protected override Expression VisitLambda<T>( Expression<T> node ) => node;
    }
}
