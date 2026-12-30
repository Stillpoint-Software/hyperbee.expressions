using System.Linq.Expressions;
using Hyperbee.Collections;
using Hyperbee.Expressions.CompilerServices.Transitions;
using Hyperbee.Expressions.Internal;
using Hyperbee.Expressions.Visitors;

namespace Hyperbee.Expressions.CompilerServices.Lowering;

internal class EnumerableLoweringVisitor : BaseLoweringVisitor<EnumerableLoweringInfo>
{
    public override EnumerableLoweringInfo Transform(
        Type resultType,
        ParameterExpression[] localVariables,
        Expression[] expressions,
        LinkedDictionary<ParameterExpression, ParameterExpression> scopedVariables = null )
    {
        ThrowIf.Null( expressions, nameof( expressions ) );
        ThrowIf.Zero( expressions.Length, nameof( expressions ) );

        // One for every pass, because each of them asks about mostly the same nodes

        ExpressionMatcher = new ExpressionMatcher( IsLowered );

        var (variables, rewritten) = JumpRewriter.Rewrite( localVariables, expressions, ExpressionMatcher );
        rewritten = VariableRewriter.Rewrite( variables, rewritten, ExpressionMatcher, IsEnclosing );
        rewritten = OperandRewriter.Rewrite( variables, rewritten, ExpressionMatcher );

        VariableResolver = new VariableResolver( variables, scopedVariables, States );

        VisitExpressions( rewritten );

        StateOptimizer.Optimize( States );

        ThrowIfInvalid();

        return new EnumerableLoweringInfo
        {
            Scopes = States.Scopes,
            Locals = SpanFlow.GetLocals( scopedVariables, States.Scopes ),
            ScopedVariables = scopedVariables,
            Variables = localVariables
        };

        // helpers

        static bool IsLowered( Expression expr ) => expr is YieldExpression or EnumerableBlockExpression;

        bool IsEnclosing( ParameterExpression variable ) => scopedVariables?.ContainsKey( variable ) ?? false;

        void ThrowIfInvalid()
        {
            if ( States.Scopes[0].States.Count == 0 )
                throw new LoweringException( $"Evaluation of the {nameof( expressions )} parameter resulted in empty states." );
        }

    }

    // Visit methods

    protected override Expression VisitExtension( Expression node )
    {
        return node switch
        {
            YieldExpression yieldExpression => VisitYieldExtension( yieldExpression ),

            // Nested yield blocks should be visited by their own visitor,
            // but nested variables must be replaced
            EnumerableBlockExpression => VariableResolver.Resolve( node ),

            // Lowering visitor shouldn't be used by extensions directly
            // since it changes the shape of the code
            _ => Visit( node.Reduce() )
        };
    }

    protected Expression VisitYieldExtension( YieldExpression node )
    {
        var updatedNode = Visit( node.Value );

        var joinState = States.EnterState( out var sourceState );

        var resultVariable = VariableResolver.GetResultVariable( node, sourceState.StateId );

        var yieldTransition = new YieldTransition
        {
            Value = updatedNode,
            StateId = sourceState.StateId,
            TargetNode = joinState,
        };

        States.AddJumpCase( joinState.NodeLabel, joinState.StateId, PendingFinally, IsInFinally );

        sourceState.Result.Variable = resultVariable;
        joinState.Result.Value = resultVariable;

        States.ExitState( sourceState, yieldTransition );

        return ConvertToExpression( sourceState );
    }
}
