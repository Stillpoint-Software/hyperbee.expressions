using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices.Lowering;

/// <summary>
/// Gives each pass of a lowered <c>foreach</c> an element of its own.
/// </summary>
/// <remarks>
/// <para>
/// Lowering keeps a variable in a field of the state machine, which all the passes of a loop
/// share. That is enough until something made in one pass outlives it, such as a lambda. So
/// when the body has one that uses the element, the element moves into a cell, and what keeps
/// it gets the cell of the pass that made it:
/// </para>
/// <code>
/// cell = new StrongBox( element ); ... (c => () => c.Value)( cell ) ...
/// </code>
/// <para>
/// The cell is passed to a lambda because lowering leaves those alone. A variable of a block
/// would become a field again.
/// </para>
/// </remarks>
internal sealed class PassVariableRewriter : ExpressionVisitor
{
    private readonly ParameterExpression _element;
    private readonly ParameterExpression _cell;

    // What the element is replaced with where the visitor is

    private MemberExpression _value;
    private bool _isKept;

    private bool IsInKept => _value.Expression != _cell;

    private PassVariableRewriter( ParameterExpression element )
    {
        _element = element;
        _cell = Variable( typeof( StrongBox<> ).MakeGenericType( element.Type ), element.Name );
        _value = Field( _cell, "Value" );
    }

    /// <summary>
    /// Reduces an extension that is going to be lowered.
    /// </summary>
    public static Expression Reduce( Expression node )
    {
        return node is ForEachExpression loop ? Rewrite( loop ).Reduce() : node.Reduce();
    }

    // Returns the loop unchanged when nothing in its body keeps the element

    private static ForEachExpression Rewrite( ForEachExpression node )
    {
        var rewriter = new PassVariableRewriter( node.Element );
        var body = rewriter.Visit( node.Body );

        if ( !rewriter._isKept )
            return node;

        var cell = rewriter._cell;
        var constructor = cell.Type.GetConstructor( [node.Element.Type] )!;

        return new ForEachExpression(
            node.Collection,
            node.Element,
            Block( [cell], Assign( cell, New( constructor, node.Element ) ), body ),
            node.BreakLabel,
            node.ContinueLabel );
    }

    protected override Expression VisitParameter( ParameterExpression node ) => node == _element ? _value : node;

    // A declaration of the same variable object hides the element

    protected override Expression VisitBlock( BlockExpression node )
    {
        return node.Variables.Contains( _element ) ? node : base.VisitBlock( node );
    }

    protected override CatchBlock VisitCatchBlock( CatchBlock node )
    {
        return node.Variable == _element ? node : base.VisitCatchBlock( node );
    }

    protected override Expression VisitBinary( BinaryExpression node )
    {
        // The interpreter writes to a copy when it assigns a member of a struct that is in a field

        if ( HoistingVisitor.IsStructMemberAssignment( node, out var member ) && member.Expression == _element )
            return HoistingVisitor.AssignStructMember( node.Type, member, _value, Visit( node.Right ) );

        if ( node.Conversion == null )
            return base.VisitBinary( node );

        // A conversion has to stay a lambda. It runs at once, so it can use the cell of the block.

        var conversion = node.Conversion.Parameters.Contains( _element )
            ? node.Conversion
            : Lambda( node.Conversion.Type, Visit( node.Conversion.Body ), node.Conversion.Parameters );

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
        return node.Parameters.Contains( _element ) ? node : Keep( node, () => base.VisitLambda( node ) );
    }

    protected override Expression VisitRuntimeVariables( RuntimeVariablesExpression node )
    {
        return Keep( node, () => HoistedRuntimeVariables.Replace( node, x => (Expression) VisitParameter( x ) ) );
    }

    protected override Expression VisitExtension( Expression node )
    {
        if ( node is ICoroutineBoundary boundary )
            return boundary.Variables.Contains( _element ) ? node : Keep( node, () => base.VisitExtension( node ) );

        if ( !ExtensionReducer.CanReduce( node ) )
            return base.VisitExtension( node );

        // A loop in the body needs a cell too, and can't be told from other loops once it is reduced

        return Visit( IsInKept ? node.Reduce() : Reduce( node ) );
    }

    private Expression Keep( Expression node, Func<Expression> visit )
    {
        // Something inside what is kept has the cell already

        if ( IsInKept )
            return visit();

        if ( !FreeVariableScanner.Find( [], [node], out _ ).Contains( _element ) )
            return node;

        _isKept = true;

        var cell = Parameter( _cell.Type, _cell.Name );
        var value = _value;

        _value = Field( cell, "Value" );
        var kept = visit();
        _value = value;

        return Invoke( Lambda( kept, cell ), _cell );
    }
}
