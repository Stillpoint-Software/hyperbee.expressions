using System.Linq.Expressions;
using Hyperbee.Collections;
using Hyperbee.Expressions.CompilerServices.Transitions;

namespace Hyperbee.Expressions.CompilerServices.Lowering;

/// <summary>
/// Finds the variables of a type such as <see cref="ReadOnlySpan{T}"/> that a state machine declares
/// as locals, and makes sure that none is kept across an await or a yield.
/// </summary>
/// <remarks>
/// A local loses its value when the machine is suspended. So where the machine resumes, nothing may
/// read the variable before it is set again. The states are followed backward from each read, as C#
/// does, until there is nothing new to find.
/// </remarks>
internal sealed class SpanFlow
{
    private readonly ParameterExpression _variable;
    private readonly IReadOnlyList<StateContext.Scope> _scopes;
    private readonly Dictionary<StateContext.Scope, TryCatchTransition> _tries;

    // The labels, and the loops, where the value of the variable is still needed

    private readonly HashSet<object> _needed = [];
    private bool _changed;

    // Whether a handler around the current expression needs the value

    private bool _neededByHandler;

    private SpanFlow( ParameterExpression variable, IReadOnlyList<StateContext.Scope> scopes, Dictionary<StateContext.Scope, TryCatchTransition> tries )
    {
        _variable = variable;
        _scopes = scopes;
        _tries = tries;
    }

    /// <summary>
    /// Gets the variables that have to be locals of the state machine.
    /// </summary>
    /// <exception cref="LoweringException">One of them is kept across an await or a yield.</exception>
    public static ParameterExpression[] GetLocals(
        LinkedDictionary<ParameterExpression, ParameterExpression> scopedVariables,
        IReadOnlyList<StateContext.Scope> scopes )
    {
        List<ParameterExpression> locals = null;
        Dictionary<StateContext.Scope, TryCatchTransition> tries = null;

        foreach ( var (variable, scoped) in scopedVariables.EnumerateItems( LinkedNode.Current ) )
        {
            if ( !scoped.Type.IsByRefLike )
                continue;

            tries ??= scopes
                .SelectMany( scope => scope.States )
                .Select( state => state.Transition )
                .OfType<TryCatchTransition>()
                .ToDictionary( transition => transition.StateScope );

            if ( new SpanFlow( scoped, scopes, tries ).IsKept() )
                throw new LoweringException( $"The variable '{variable.Name}' of type {variable.Type} can't be kept across an await or a yield." );

            locals ??= [];
            locals.Add( scoped );
        }

        return locals == null ? [] : [.. locals];
    }

    private bool IsKept()
    {
        do
        {
            _changed = false;

            for ( var index = _scopes.Count - 1; index >= 0; index-- )
            {
                var states = _scopes[index].States;

                for ( var state = states.Count - 1; state >= 0; state-- )
                    VisitState( _scopes[index], states[state] );
            }
        } while ( _changed );

        foreach ( var scope in _scopes )
        {
            // An enumerable that is disposed resumes in the finally

            if ( scope.JumpCases.Any( jumpCase => IsNeeded( jumpCase.PendingFinally ) ) )
                return true;

            foreach ( var state in scope.States )
            {
                var resumesAt = state.Transition switch
                {
                    AwaitTransition transition => transition.TargetNode,
                    YieldTransition { Value: not null } transition => transition.TargetNode,
                    _ => null
                };

                if ( IsNeeded( resumesAt ) )
                    return true;
            }
        }

        return false;
    }

    private bool IsNeeded( StateNode state ) => state != null && _needed.Contains( state.NodeLabel );

    private void Need( object place, bool needed )
    {
        if ( needed && place != null && _needed.Add( place ) )
            _changed = true;
    }

    // States

    private void VisitState( StateContext.Scope scope, StateNode state )
    {
        _neededByHandler = false;

        for ( var current = scope; current != null; current = current.Parent )
        {
            if ( _tries.TryGetValue( current, out var transition ) )
                _neededByHandler |= IsNeededByHandler( transition );
        }

        var needed = BeforeTransition( state.Transition );

        // The state saves the value of its last expression, or else the one that it was given

        var (variable, value) = state.Result;

        if ( variable == _variable )
            needed = false;

        if ( state.Expressions.Count == 0 && value == _variable )
            needed = true;

        for ( var index = state.Expressions.Count - 1; index >= 0; index-- )
            needed = Before( state.Expressions[index], needed );

        Need( state.NodeLabel, needed || _neededByHandler );
    }

    private bool IsNeededByHandler( TryCatchTransition transition ) =>
        IsNeeded( transition.FinallyNode )
        || transition.CatchBlocks.Any( block => IsNeeded( block.UpdateBody ) || Before( block.Filter, false ) );

    private bool BeforeTransition( Transition transition )
    {
        switch ( transition )
        {
            case GotoTransition jump:
                return IsNeeded( jump.TargetNode );

            case LoopTransition loop:
                return IsNeeded( loop.BodyNode );

            case ConditionalTransition condition:
                return Before( condition.Test, IsNeeded( condition.IfTrue ) || IsNeeded( condition.IfFalse ) );

            case SwitchTransition choice:
                var needed = IsNeeded( choice.DefaultNode );

                for ( var index = choice.CaseNodes.Count - 1; index >= 0; index-- )
                    needed = Before( choice.CaseNodes[index].TestValues, needed || IsNeeded( choice.CaseNodes[index].Body ) );

                return Before( choice.SwitchValue, needed );

            case TryCatchTransition region:
                return IsNeeded( region.TryNode ) || IsNeededByHandler( region );

            case AwaitTransition suspend:
                return Before( suspend.Target, IsNeeded( suspend.TargetNode ) );

            case YieldTransition suspend:
                return Before( suspend.Value, IsNeeded( suspend.TargetNode ) );

            default:
                return false;
        }
    }

    // Expressions. Each tells if the value is needed before it, given if it is needed after it.

    private bool Before( Expression node, bool after )
    {
        if ( node == null )
            return after;

        var needed = StackGuard.HasRoom ? BeforeNode( node, after ) : BeforeOnNewStack( node, after );

        return needed || _neededByHandler;
    }

    private bool BeforeOnNewStack( Expression node, bool after ) => StackGuard.Run( () => BeforeNode( node, after ) );

    private bool Before( IReadOnlyList<Expression> nodes, bool after )
    {
        for ( var index = nodes.Count - 1; index >= 0; index-- )
            after = Before( nodes[index], after );

        return after;
    }

    private bool BeforeNode( Expression node, bool after )
    {
        switch ( node )
        {
            case ParameterExpression:
                return after || node == _variable;

            case BinaryExpression { NodeType: ExpressionType.Assign } assign when assign.Left == _variable:
                return Before( assign.Right, false );

            case BinaryExpression { NodeType: ExpressionType.AndAlso or ExpressionType.OrElse or ExpressionType.Coalesce } either:
                return Before( either.Left, after || Before( either.Right, after ) );

            case BlockExpression block:
                return Before( block.Expressions, after );

            case ConditionalExpression condition:
                var ifTrue = Before( condition.IfTrue, after );
                return Before( condition.Test, Before( condition.IfFalse, after ) || ifTrue );

            case GotoExpression jump:
                return Before( jump.Value, _needed.Contains( jump.Target ) );

            case LabelExpression label:
                Need( label.Target, after );
                return Before( label.DefaultValue, after );

            case LoopExpression loop:
                Need( loop.BreakLabel, after );

                var body = Before( loop.Body, _needed.Contains( loop ) );

                Need( loop, body );
                Need( loop.ContinueLabel, body );
                return body;

            case SwitchExpression choice:
                return BeforeSwitch( choice, after );

            case TryExpression region:
                return BeforeTry( region, after );

            // What uses the variable apart from the state machine is refused before lowering

            case LambdaExpression or ICoroutineBoundary:
                return after;

            case not null when node.NodeType == ExpressionType.Extension && ExtensionReducer.CanReduce( node ):
                return Before( node.Reduce(), after );

            default:
                return Before( ChildCollector.Collect( node ), after );
        }
    }

    private bool BeforeSwitch( SwitchExpression node, bool after )
    {
        var needed = Before( node.DefaultBody, after );

        for ( var index = node.Cases.Count - 1; index >= 0; index-- )
        {
            var body = Before( node.Cases[index].Body, after );
            needed = Before( node.Cases[index].TestValues, needed || body );
        }

        return Before( node.SwitchValue, needed );
    }

    private bool BeforeTry( TryExpression node, bool after )
    {
        var outer = _neededByHandler;
        var last = node.Finally ?? node.Fault;

        var afterBody = Before( last, after );

        if ( last != null )
            _neededByHandler |= afterBody;

        var needed = false;

        foreach ( var handler in node.Handlers )
            needed |= Before( handler.Filter, Before( handler.Body, afterBody ) );

        _neededByHandler |= needed;
        needed = Before( node.Body, afterBody );
        _neededByHandler = outer;

        return needed;
    }

    /// <summary>
    /// Gets the operands of an expression, in the order that they are evaluated in.
    /// </summary>
    private sealed class ChildCollector : ExpressionVisitor
    {
        private List<Expression> _children;

        public static IReadOnlyList<Expression> Collect( Expression node )
        {
            var collector = new ChildCollector();
            collector.Visit( node );

            return collector._children;
        }

        public override Expression Visit( Expression node )
        {
            if ( _children == null )
            {
                _children = [];
                return base.Visit( node );
            }

            if ( node != null )
                _children.Add( node );

            return node;
        }
    }
}
