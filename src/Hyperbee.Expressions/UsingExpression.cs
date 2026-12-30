using System.Linq.Expressions;
using Hyperbee.Expressions.CompilerServices;

namespace Hyperbee.Expressions;

public class UsingExpression : Expression
{
    public ParameterExpression DisposeVariable { get; }
    public Expression Disposable { get; }
    public Expression Body { get; }

    internal UsingExpression( ParameterExpression variable, Expression disposable, Expression body )
    {
        if ( !typeof( IDisposable ).IsAssignableFrom( disposable.Type ) )
            throw new ArgumentException( $"The disposable expression must return an {nameof( IDisposable )}.", nameof( disposable ) );

        DisposeVariable = variable;
        Disposable = disposable;
        Body = body;
    }

    public override Type Type => Body.Type;
    public override ExpressionType NodeType => ExpressionType.Extension;

    public override bool CanReduce => true;

    private Expression _reduced;

    // Kept, because a block is scanned several times, and each scan reduces the expression again

    public override Expression Reduce() => _reduced ??= CreateBlock();

    private BlockExpression CreateBlock()
    {
        var disposableVariable = DisposeVariable ?? Variable( Disposable.Type );
        var disposableAssignment = Assign( disposableVariable, Disposable );

        // The interface method, because a type can implement Dispose explicitly. A struct is called in
        // place, because a boxed copy would be the one disposed.

        var type = disposableVariable.Type;
        var dispose = typeof( IDisposable ).GetMethod( nameof( IDisposable.Dispose ) )!;

        Expression finallyBlock = Call( disposableVariable, dispose );

        if ( !type.IsValueType )
            finallyBlock = IfThen( ReferenceNotEqual( disposableVariable, Constant( null, type ) ), finallyBlock );

        return Block(
            [disposableVariable],
            disposableAssignment,
            TryFinally( Body, finallyBlock )
        );
    }

    protected override Expression VisitChildren( ExpressionVisitor visitor )
    {
        var (variables, children) = DeclaredScope.Visit( visitor, [DisposeVariable], Disposable, Body );

        return variables[0] == DisposeVariable && children[0] == Disposable && children[1] == Body
            ? this
            : new UsingExpression( variables[0], children[0], children[1] );
    }
}

public static partial class ExpressionExtensions
{
    public static UsingExpression Using( ParameterExpression variable, Expression disposable, Expression body )
    {
        return new UsingExpression( variable, disposable, body );
    }

    public static UsingExpression Using( Expression disposable, Expression body )
    {
        return new UsingExpression( null, disposable, body );
    }
}
