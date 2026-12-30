using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.Visitors;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices.Lowering;

/// <summary>
/// Gives a variable that something keeps a new cell each time its block is entered.
/// </summary>
/// <remarks>
/// <para>
/// Lowering keeps a variable in a field of the state machine, so all the passes of a loop share
/// it. That is enough until something made in one pass outlives it, such as a lambda. Compiled
/// without lowering, that lambda has the variable of its own pass. So a variable that a lambda, a
/// nested coroutine or a RuntimeVariables uses moves into a cell, and what keeps it gets the cell
/// of the pass that made it:
/// </para>
/// <code>
/// cell = new StrongBox(); cell.Value = ...; (c => () => c.Value)( cell )
/// </code>
/// <para>
/// The cell is passed to a lambda because lowering leaves those alone. A variable of a block
/// would become a field again.
/// </para>
/// </remarks>
internal sealed class CellRewriter : DeepVisitor, ITracksDeclarations
{
    private readonly ExpressionMatcher _matcher;
    private readonly HashSet<ParameterExpression> _kept;

    // The cell that each variable is in where the visitor is

    private Dictionary<ParameterExpression, ParameterExpression> _cells = [];

    private bool _isInKept;
    private bool _isInLoweredTry;

    private CellRewriter( ExpressionMatcher matcher, HashSet<ParameterExpression> kept )
    {
        _matcher = matcher;
        _kept = kept;
    }

    /// <summary>
    /// Rewrites the expressions of a block.
    /// </summary>
    /// <param name="expressions">The block's expressions, with every extension that is lowered reduced.</param>
    /// <param name="lowered">Matches the expressions that cause what contains them to be lowered.</param>
    public static Expression[] Rewrite( Expression[] expressions, ExpressionMatcher lowered )
    {
        var kept = KeptVariableScanner.Find( expressions );

        return kept.Count == 0
            ? expressions
            : Array.ConvertAll( expressions, new CellRewriter( lowered, kept ).Visit );
    }

    public override Expression Visit( Expression node )
    {
        // What is not lowered keeps its variables, so it changes only to use one that has a cell

        return node == null || _cells.Count == 0 && !_matcher.HasMatch( node ) ? node : base.Visit( node );
    }

    protected override Expression VisitParameter( ParameterExpression node )
    {
        return _cells.TryGetValue( node, out var cell ) ? Field( cell, "Value" ) : node;
    }

    protected override Expression VisitBlock( BlockExpression node )
    {
        var moved = _isInKept || !_matcher.HasMatch( node ) ? [] : node.Variables.Where( _kept.Contains ).ToArray();

        return Declare( node.Variables, moved, () =>
        {
            if ( moved.Length == 0 )
                return base.VisitBlock( node );

            var cells = Array.ConvertAll( moved, variable => _cells[variable] );

            return Block(
                node.Type,
                [.. node.Variables.Except( moved ), .. cells],
                [.. cells.Select( cell => Assign( cell, New( cell.Type ) ) ), .. Visit( node.Expressions )] );
        } );
    }

    protected override Expression VisitTry( TryExpression node )
    {
        // A handler of a lowered try gets a state of its own, whatever is in it

        var outer = _isInLoweredTry;
        _isInLoweredTry = !_isInKept && _matcher.HasMatch( node );

        var handlers = Visit( node.Handlers, VisitCatchBlock );
        _isInLoweredTry = outer;

        return node.Update( Visit( node.Body ), handlers, Visit( node.Finally ), Visit( node.Fault ) );
    }

    protected override CatchBlock VisitCatchBlock( CatchBlock node )
    {
        var isLowered = _isInLoweredTry;
        _isInLoweredTry = false;

        try
        {
            if ( node.Variable == null )
                return base.VisitCatchBlock( node );

            if ( !isLowered || !_kept.Contains( node.Variable ) )
                return Declare( [node.Variable], [], () => base.VisitCatchBlock( node ) );

            // The filter runs before the handler has a cell

            var filter = Declare( [node.Variable], [], () => Visit( node.Filter ) );

            return Declare( [node.Variable], [node.Variable], () =>
            {
                var cell = _cells[node.Variable];
                var create = Assign( cell, New( cell.Type.GetConstructor( [node.Variable.Type] )!, node.Variable ) );

                return node.Update( node.Variable, filter, Block( node.Body.Type, [cell], create, Visit( node.Body ) ) );
            } );
        }
        finally
        {
            _isInLoweredTry = isLowered;
        }
    }

    protected override Expression VisitBinary( BinaryExpression node )
    {
        // The interpreter writes to a copy when it assigns a member of a struct that is in a field

        if ( HoistingVisitor.IsStructMemberAssignment( node, out var member ) && Visit( member.Expression ) is MemberExpression field )
            return HoistingVisitor.AssignStructMember( node.Type, member, field, Visit( node.Right ) );

        if ( node.Conversion == null )
            return base.VisitBinary( node );

        // A conversion has to stay a lambda. It runs at once, so it can use the cell of the block.

        var conversion = Declare( node.Conversion.Parameters, [], () =>
            Lambda( node.Conversion.Type, Visit( node.Conversion.Body ), node.Conversion.Parameters ) );

        return node.Update( Visit( node.Left ), conversion, Visit( node.Right ) );
    }

    protected override Expression VisitUnary( UnaryExpression node )
    {
        return node.NodeType == ExpressionType.Quote
            ? Keep( node, () => base.VisitUnary( node ) )
            : base.VisitUnary( node );
    }

    protected override Expression VisitLambda<T>( Expression<T> node )
    {
        return Keep( node, () => Declare( node.Parameters, [], () => base.VisitLambda( node ) ) );
    }

    protected override Expression VisitRuntimeVariables( RuntimeVariablesExpression node )
    {
        return Keep( node, () => HoistedRuntimeVariables.Replace( node, VisitParameter ) );
    }

    protected override Expression VisitExtension( Expression node )
    {
        if ( node is ICoroutineBoundary boundary )
            return Keep( node, () => Declare( boundary.Variables, [], () => base.VisitExtension( node ) ) );

        return ExtensionReducer.CanReduce( node ) ? Visit( node.Reduce() ) : base.VisitExtension( node );
    }

    // Visits the scope of a declaration. It hides variables around it that are the same objects,
    // and the ones in moved get a cell.

    private T Declare<T>( IReadOnlyList<ParameterExpression> variables, ParameterExpression[] moved, Func<T> visit )
    {
        if ( moved.Length == 0 && !variables.Any( _cells.ContainsKey ) )
            return visit();

        var outer = _cells;
        _cells = new Dictionary<ParameterExpression, ParameterExpression>( outer );

        foreach ( var variable in variables )
            _cells.Remove( variable );

        foreach ( var variable in moved )
            _cells[variable] = Variable( typeof( StrongBox<> ).MakeGenericType( variable.Type ), variable.Name );

        var result = visit();
        _cells = outer;

        return result;
    }

    // Gives something that can outlive the pass the cells it uses

    private Expression Keep( Expression node, Func<Expression> visit )
    {
        if ( _isInKept ) // what is around it has the cells already
            return visit();

        var used = FreeVariableScanner.Find( [], [node], out _ ).Where( _cells.ContainsKey ).ToArray();

        if ( used.Length == 0 )
            return node;

        var outer = _cells;
        _cells = used.ToDictionary( variable => variable, variable => Parameter( outer[variable].Type, variable.Name ) );
        _isInKept = true;

        var kept = visit();
        var parameters = Array.ConvertAll( used, variable => _cells[variable] );

        _isInKept = false;
        _cells = outer;

        return Invoke( Lambda( kept, parameters ), used.Select( variable => outer[variable] ) );
    }

    /// <summary>
    /// Finds the variables that are used by something that can outlive the block they are in.
    /// </summary>
    public static HashSet<ParameterExpression> FindKeptVariables( Expression[] expressions ) => KeptVariableScanner.Find( expressions );

    private sealed class KeptVariableScanner : DeepVisitor
    {
        private readonly HashSet<ParameterExpression> _found = [];

        public static HashSet<ParameterExpression> Find( Expression[] expressions )
        {
            var scanner = new KeptVariableScanner();

            foreach ( var expression in expressions )
                scanner.Visit( expression );

            return scanner._found;
        }

        protected override Expression VisitLambda<T>( Expression<T> node ) => Add( node );

        protected override Expression VisitRuntimeVariables( RuntimeVariablesExpression node ) => Add( node );

        protected override Expression VisitExtension( Expression node )
        {
            if ( node is ICoroutineBoundary )
                return Add( node );

            return ExtensionReducer.CanReduce( node ) ? Visit( node.Reduce() ) : base.VisitExtension( node );
        }

        private Expression Add( Expression node )
        {
            _found.UnionWith( FreeVariableScanner.Find( [], [node], out _ ) );
            return node;
        }
    }
}
