using System.Linq.Expressions;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// Finds whether a coroutine body shares a variable with code that is compiled apart from it.
/// </summary>
/// <remarks>
/// A body emitted into the state machine's own method has no closure, and the machine has no
/// type to capture while it is being built. So a lambda or a nested coroutine that uses a
/// variable of the body, or a body that uses one from around it, needs a delegate instead:
/// there the compiler shares the variable as it does for any nested lambda.
/// </remarks>
internal sealed class SharedVariableScanner : ExpressionVisitor
{
    private bool _found;

    public static bool HasSharedVariables(
        IReadOnlyList<ParameterExpression> variables,
        IReadOnlyList<Expression> expressions,
        ExternVariables externVariables )
    {
        // Those in externVariables travel by field, so the body does not share them.

        if ( externVariables == null && FreeVariableScanner.Find( variables, expressions, out _ ).Count > 0 )
            return true;

        var scanner = new SharedVariableScanner();

        for ( var index = 0; index < expressions.Count && !scanner._found; index++ )
            scanner.Visit( expressions[index] );

        return scanner._found;
    }

    public override Expression Visit( Expression node ) => _found ? node : base.Visit( node );

    protected override Expression VisitLambda<T>( Expression<T> node )
    {
        // A lambda within this one shares nothing more with the body.

        _found = FreeVariableScanner.HasFreeVariables( node );
        return node;
    }

    protected override Expression VisitRuntimeVariables( RuntimeVariablesExpression node )
    {
        _found = true; // its variables are reached through lambdas
        return node;
    }

    protected override Expression VisitExtension( Expression node )
    {
        if ( node is not ICoroutineBoundary boundary )
            return base.VisitExtension( node );

        _found = FreeVariableScanner.Find( boundary.Variables, boundary.Expressions, out _ ).Count > 0;
        return node;
    }
}
