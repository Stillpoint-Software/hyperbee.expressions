using System.Linq.Expressions;
using Hyperbee.Expressions.CompilerServices.Transitions;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices;

internal static class JumpTableBuilder
{
    public static Expression Build( StateContext.Scope current, IReadOnlyList<StateContext.Scope> scopes, Expression stateField )
    {
        var jumpCases = current.JumpCases;

        var jumpTable = new List<SwitchCase>( jumpCases.Count );

        foreach ( var (label, stateId, _) in jumpCases )
        {
            // Go to the result of awaiter.
            //
            // Return to the running state before resuming. The state field is a
            // state-machine field, and a jump table inside a loop (the one a try region
            // emits) is re-evaluated on every iteration; a stale id would dispatch back
            // to a resume point that has already run.

            var resultJumpExpression = SwitchCase(
                Block(
                    Assign( stateField, Constant( Transition.RunningState ) ),
                    Goto( label )
                ),
                Constant( stateId )
            );

            jumpTable.Add( resultJumpExpression );
        }

        // Loop over scopes and flatten; nested by parent

        for ( var index = 0; index < scopes.Count; index++ )
        {
            var childScope = scopes[index];

            if ( childScope.Parent != current )
                continue;

            var testValues = GetNestedTestValues( childScope, scopes );

            if ( testValues.Count <= 0 )
                continue;

            var nestedJumpExpression = SwitchCase(
                Goto( childScope.InitialLabel ),
                testValues
            );

            jumpTable.Add( nestedJumpExpression );
        }

        // A scope may own no jump cases and still need a table: an await nested in a
        // child scope (e.g. a try region) resumes through the parent scope.

        if ( jumpTable.Count == 0 )
            return Empty();

        return Switch(
            stateField,
            [.. jumpTable]
        );
    }

    /// <summary>
    /// Where an enumerable goes when it is disposed while it is suspended in a scope: to the
    /// finally that is pending there, or out of the machine. It never runs on from the yield.
    /// </summary>
    /// <remarks>
    /// Only for the states that the scope owns. One of a nested scope arrives here first, and
    /// goes on to its own table.
    /// </remarks>
    public static Expression BuildDispose( StateContext.Scope current, StateMachineInfo stateMachineInfo )
    {
        if ( stateMachineInfo is not EnumerableStateMachineInfo info )
            return Empty();

        // The machine is running again, so an exception from the finally does not run it twice

        var cases = current.JumpCases
            .Where( jumpCase => !jumpCase.IsInFinally )
            .GroupBy( jumpCase => jumpCase.PendingFinally )
            .Select( group => SwitchCase(
                Block(
                    typeof( void ),
                    Assign( info.StateField, Constant( Transition.RunningState ) ),
                    group.Key != null ? Goto( group.Key.NodeLabel ) : Leave( info ) ),
                group.Select( jumpCase => Constant( jumpCase.StateId ) ) ) )
            .ToArray();

        return cases.Length == 0
            ? Empty()
            : IfThen( info.DisposingField, Switch( info.StateField, cases ) );
    }

    /// <summary>
    /// Tells if an enumerable has no finally that a yield can be in, so that there is nothing to run
    /// when it is disposed.
    /// </summary>
    public static bool HasNoFinally( IReadOnlyList<StateContext.Scope> scopes ) =>
        scopes.Count == 1 && scopes[0].JumpCases.All( jumpCase => !jumpCase.IsInFinally && jumpCase.PendingFinally == null );

    /// <summary>
    /// Ends a call to MoveNext that disposes an enumerable.
    /// </summary>
    public static Expression Leave( EnumerableStateMachineInfo info ) => Block(
        Assign( info.Success, Constant( true ) ),
        Return( info.ExitLabel, Constant( false ), typeof( bool ) ) );

    private static List<ConstantExpression> GetNestedTestValues( StateContext.Scope current, IReadOnlyList<StateContext.Scope> scopes )
    {
        var testCases = new List<ConstantExpression>( current.JumpCases.Count );

        for ( var index = 0; index < current.JumpCases.Count; index++ )
        {
            testCases.Add( Constant( current.JumpCases[index].StateId ) );
        }

        var stack = new Stack<StateContext.Scope>();

        while ( true )
        {
            for ( var index = 0; index < scopes.Count; index++ )
            {
                if ( scopes[index].Parent == current )
                    stack.Push( scopes[index] );
            }

            if ( !stack.TryPop( out current ) )
                break;

            foreach ( var (_, stateId, _) in current.JumpCases )
            {
                testCases.Add( Constant( stateId ) );
            }
        }

        return testCases;
    }
}
