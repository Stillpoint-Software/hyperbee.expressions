using System.Linq.Expressions;
using Hyperbee.Expressions.CompilerServices;
using Hyperbee.Expressions.Internal;

namespace Hyperbee.Expressions;

public class ForExpression : Expression
{
    public IEnumerable<ParameterExpression> Variables { get; }
    public Expression Initialization { get; }
    public Expression Test { get; }
    public Expression Iteration { get; }
    public Expression Body { get; }

    public LabelTarget BreakLabel { get; } = Label( "break" );
    public LabelTarget ContinueLabel { get; } = Label( "continue" );

    internal ForExpression( IEnumerable<ParameterExpression> variables, Expression initialization, Expression test, Expression iteration, Expression body )
    {
        ThrowIfInvalid( test, body );

        Variables = variables ?? [];
        Initialization = initialization ?? Empty();
        Test = test;
        Iteration = iteration ?? Empty();
        Body = body;
    }

    internal ForExpression( IEnumerable<ParameterExpression> variables, Expression initialization, Expression test, Expression iteration, LoopBody body )
    {
        ThrowIfInvalid( test, body );

        Variables = variables ?? [];
        Initialization = initialization ?? Empty();
        Test = test;
        Iteration = iteration ?? Empty();
        Body = body( BreakLabel, ContinueLabel );
    }

    internal ForExpression( IEnumerable<ParameterExpression> variables, Expression initialization, Expression test, Expression iteration, Expression body, LabelTarget breakLabel, LabelTarget continueLabel )
    {
        ThrowIfInvalid( test, body );

        ThrowIf.Null( breakLabel, nameof( breakLabel ) );
        ThrowIf.Null( continueLabel, nameof( continueLabel ) );

        Variables = variables ?? [];
        Initialization = initialization ?? Empty();
        Test = test;
        Iteration = iteration ?? Empty();
        Body = body;
        BreakLabel = breakLabel;
        ContinueLabel = continueLabel;
    }

    private static void ThrowIfInvalid( Expression test, object body )
    {
        ThrowIf.Null( test, nameof( test ) );
        ThrowIf.Null( body, nameof( body ) );

        if ( test.Type != typeof( bool ) )
            throw new ArgumentException( "Test expression must return a boolean.", nameof( test ) );
    }

    public override Type Type => typeof( void );
    public override ExpressionType NodeType => ExpressionType.Extension;

    public override bool CanReduce => true;

    private Expression _reduced;

    // Kept, because a block is scanned several times, and each scan reduces the loop again

    public override Expression Reduce() => _reduced ??= CreateLoop();

    private BlockExpression CreateLoop()
    {
        // The continue label sits after the body and before the iteration, as in C#:
        // `continue` runs the iteration step, then the test. A loop-level continue
        // label would jump to the top of the loop and skip the iteration.

        return Block(
            Variables,
            Initialization,
            Loop(
                IfThenElse(
                    Test,
                    Block(
                        Body,
                        Label( ContinueLabel ),
                        Iteration
                    ),
                    Break( BreakLabel )
                ),
                BreakLabel
            )
        );
    }

    protected override Expression VisitChildren( ExpressionVisitor visitor )
    {
        ParameterExpression[] variables = [.. Variables];
        Expression[] children = [Initialization, Test, Iteration, Body];

        var (newVariables, newChildren) = DeclaredScope.Visit( visitor, variables, children );

        return DeclaredScope.IsSame( newVariables, variables ) && DeclaredScope.IsSame( newChildren, children )
            ? this
            : new ForExpression( newVariables, newChildren[0], newChildren[1], newChildren[2], newChildren[3], BreakLabel, ContinueLabel );
    }
}

public static partial class ExpressionExtensions
{
    public static ForExpression For( Expression initialization, Expression test, Expression iteration, Expression body )
    {
        return new ForExpression( [], initialization, test, iteration, body );
    }

    public static ForExpression For( Expression initialization, Expression test, Expression iteration, Expression body, LabelTarget breakLabel, LabelTarget continueLabel )
    {
        return new ForExpression( [], initialization, test, iteration, body, breakLabel, continueLabel );
    }

    public static ForExpression For( Expression initialization, Expression test, Expression iteration, LoopBody body )
    {
        return new ForExpression( [], initialization, test, iteration, body );
    }

    public static ForExpression For( IEnumerable<ParameterExpression> variables, Expression initialization, Expression test, Expression iteration, Expression body )
    {
        return new ForExpression( variables, initialization, test, iteration, body );
    }

    public static ForExpression For( IEnumerable<ParameterExpression> variables, Expression initialization, Expression test, Expression iteration, Expression body, LabelTarget breakLabel, LabelTarget continueLabel )
    {
        return new ForExpression( variables, initialization, test, iteration, body, breakLabel, continueLabel );
    }

    public static ForExpression For( IEnumerable<ParameterExpression> variables, Expression initialization, Expression test, Expression iteration, LoopBody body )
    {
        return new ForExpression( variables, initialization, test, iteration, body );
    }
}
