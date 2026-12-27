using System.Linq.Expressions;

namespace Hyperbee.Expressions.CompilerServices;

// Finds variables an expression references but does not itself bind.
//
// A state-machine body that is closed can be compiled in isolation and embedded as a
// constant delegate. One that reads an enclosing variable cannot: compiled on its own it
// would lose the variable, so it has to be compiled as part of the enclosing expression,
// where the compiler can share the variable through its own closure mechanism.
//
// Scopes are tracked, because the same variable object may be declared by a block inside the
// expression and still be used outside of that block, where it is the enclosing one.

internal sealed class FreeVariableScanner : ExpressionVisitor
{
    // How many of the scopes that the visitor is in declare a variable

    private readonly Dictionary<ParameterExpression, int> _bound = [];
    private readonly HashSet<ParameterExpression> _free = [];
    private readonly HashSet<ParameterExpression> _assigned = [];

    public static bool HasFreeVariables( LambdaExpression lambda )
    {
        var scanner = new FreeVariableScanner();

        scanner.Visit( lambda );

        return scanner._free.Count > 0;
    }

    /// <summary>
    /// The variables referenced by the given expressions that none of them declares.
    /// <paramref name="assigned"/> receives the subset that is also written.
    /// </summary>
    public static HashSet<ParameterExpression> Find(
        IReadOnlyList<ParameterExpression> declared,
        IReadOnlyList<Expression> expressions,
        out HashSet<ParameterExpression> assigned )
    {
        var scanner = new FreeVariableScanner();

        scanner.Bind( declared );

        for ( var index = 0; index < expressions.Count; index++ )
        {
            scanner.Visit( expressions[index] );
        }

        assigned = scanner._assigned;
        return scanner._free;
    }

    protected override Expression VisitParameter( ParameterExpression node )
    {
        if ( !_bound.ContainsKey( node ) )
            _free.Add( node );

        return node;
    }

    protected override Expression VisitBinary( BinaryExpression node )
    {
        if ( node.Left is ParameterExpression target && IsAssignment( node.NodeType ) && !_bound.ContainsKey( target ) )
            _assigned.Add( target );

        return base.VisitBinary( node );
    }

    protected override Expression VisitUnary( UnaryExpression node )
    {
        if ( node.Operand is ParameterExpression target && IsAssignment( node.NodeType ) && !_bound.ContainsKey( target ) )
            _assigned.Add( target );

        return base.VisitUnary( node );
    }

    protected override Expression VisitLambda<T>( Expression<T> node )
    {
        Bind( node.Parameters );
        base.VisitLambda( node );
        Unbind( node.Parameters );

        return node;
    }

    protected override Expression VisitBlock( BlockExpression node )
    {
        Bind( node.Variables );
        base.VisitBlock( node );
        Unbind( node.Variables );

        return node;
    }

    protected override CatchBlock VisitCatchBlock( CatchBlock node )
    {
        if ( node.Variable == null )
            return base.VisitCatchBlock( node );

        Bind( [node.Variable] );
        base.VisitCatchBlock( node );
        Unbind( [node.Variable] );

        return node;
    }

    protected override Expression VisitExtension( Expression node )
    {
        if ( node is not ICoroutineBoundary boundary )
        {
            // An extension can declare variables that only its reduced form shows, as a loop does

            if ( !node.CanReduce )
                return base.VisitExtension( node );

            Visit( node.Reduce() );
            return node;
        }

        Bind( boundary.Variables );
        base.VisitExtension( node );
        Unbind( boundary.Variables );

        return node;
    }

    private void Bind( IReadOnlyList<ParameterExpression> variables )
    {
        for ( var index = 0; index < variables.Count; index++ )
        {
            _bound[variables[index]] = _bound.TryGetValue( variables[index], out var count ) ? count + 1 : 1;
        }
    }

    private void Unbind( IReadOnlyList<ParameterExpression> variables )
    {
        for ( var index = 0; index < variables.Count; index++ )
        {
            var variable = variables[index];

            if ( --_bound[variable] == 0 )
                _bound.Remove( variable );
        }
    }

    private static bool IsAssignment( ExpressionType nodeType )
    {
        return nodeType is ExpressionType.Assign
            or ExpressionType.AddAssign or ExpressionType.AddAssignChecked
            or ExpressionType.SubtractAssign or ExpressionType.SubtractAssignChecked
            or ExpressionType.MultiplyAssign or ExpressionType.MultiplyAssignChecked
            or ExpressionType.DivideAssign or ExpressionType.ModuloAssign
            or ExpressionType.PowerAssign
            or ExpressionType.AndAssign or ExpressionType.OrAssign or ExpressionType.ExclusiveOrAssign
            or ExpressionType.LeftShiftAssign or ExpressionType.RightShiftAssign
            or ExpressionType.PreIncrementAssign or ExpressionType.PreDecrementAssign
            or ExpressionType.PostIncrementAssign or ExpressionType.PostDecrementAssign;
    }
}
