using System.Linq.Expressions;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// A visitor that knows itself which variables an extension declares, so it gets the children without a block.
/// </summary>
internal interface ITracksDeclarations;

/// <summary>
/// Visits the children of an expression that declares variables.
/// </summary>
/// <remarks>
/// A compiler reduces an extension, except in a quoted lambda, where it only visits the children.
/// It has to see there which variables the extension declares, or it reports that they are not
/// defined. A visitor knows declarations by the blocks they are in, so it gets the children in a block.
/// </remarks>
internal static class DeclaredScope
{
    /// <summary>
    /// Visits expressions in the scope of variables.
    /// </summary>
    /// <param name="visitor">The visitor.</param>
    /// <param name="variables">The variables that are declared. A null is left out, and stays null in the result.</param>
    /// <param name="expressions">The expressions that can use the variables.</param>
    /// <returns>What the visitor made of the variables and the expressions, in the same order.</returns>
    public static (ParameterExpression[] Variables, Expression[] Expressions) Visit(
        ExpressionVisitor visitor,
        IReadOnlyList<ParameterExpression> variables,
        params Expression[] expressions )
    {
        var declared = variables.Where( variable => variable != null ).ToArray();

        if ( declared.Length > 0
            && visitor is not ITracksDeclarations
            && visitor.Visit( Expression.Block( declared, expressions ) ) is BlockExpression block
            && block.Variables.Count == declared.Length
            && block.Expressions.Count == expressions.Length )
        {
            var next = 0;
            return ([.. variables.Select( variable => variable == null ? null : block.Variables[next++] )], [.. block.Expressions]);
        }

        // Nothing is declared, or the visitor changes what a block consists of, such as one that
        // adds a statement to each. What it adds has no place here, so it gets the parts instead.

        return (
            [.. variables.Select( variable => visitor.Visit( variable ) as ParameterExpression ?? variable )],
            [.. expressions.Select( visitor.Visit )]);
    }

    /// <summary>
    /// Tells if two lists have the same objects.
    /// </summary>
    public static bool IsSame( IReadOnlyList<Expression> left, IReadOnlyList<Expression> right ) =>
        left.Count == right.Count && !left.Where( ( expression, index ) => !ReferenceEquals( expression, right[index] ) ).Any();
}
