using System.Linq.Expressions;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices.Transitions;

internal class FinalTransition : Transition
{
    internal override StateNode FallThroughNode => null;

    internal override void Optimize( HashSet<LabelTarget> references )
    {
        // nop
    }

    public override void AddExpressions( List<Expression> expressions, StateMachineContext context )
    {
        var (variable, value) = context.StateNode.Result;

        if ( variable == null )
        {
            return;
        }

        // A block without a result completes with null. The value that this state was given is
        // that of an earlier statement, such as an await, and not a result of the block.

        if ( variable.Type == typeof( IVoidResult ) )
        {
            expressions.Add( Assign( variable, Constant( null, typeof( IVoidResult ) ) ) );
            return;
        }

        if ( expressions.Count <= 1 || expressions[^1].Type == typeof( void ) )
        {
            value ??= Constant( null, typeof( IVoidResult ) );
            expressions.Add( Assign( variable, EnsureConvert( value, variable.Type ) ) );
            return;
        }

        if ( expressions.Count > 1 )
        {
            var lastExpression = expressions[^1];

            if ( CanHold( variable.Type, lastExpression.Type ) )
            {
                expressions[^1] = Assign( variable, EnsureConvert( lastExpression, variable.Type ) );
            }
        }
    }
}
