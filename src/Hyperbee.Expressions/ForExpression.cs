using System.Linq.Expressions;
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

        Variables = variables;
        Initialization = initialization;
        Test = test;
        Iteration = iteration;
        Body = body;
    }

    internal ForExpression( IEnumerable<ParameterExpression> variables, Expression initialization, Expression test, Expression iteration, LoopBody body )
    {
        ThrowIfInvalid( test, body );

        Variables = variables;
        Initialization = initialization;
        Test = test;
        Iteration = iteration;
        Body = body( BreakLabel, ContinueLabel );
    }

    internal ForExpression( IEnumerable<ParameterExpression> variables, Expression initialization, Expression test, Expression iteration, Expression body, LabelTarget breakLabel, LabelTarget continueLabel )
    {
        ThrowIfInvalid( test, body );

        ThrowIf.Null( breakLabel, nameof( breakLabel ) );
        ThrowIf.Null( continueLabel, nameof( continueLabel ) );

        Variables = variables;
        Initialization = initialization;
        Test = test;
        Iteration = iteration;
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

    public override Expression Reduce()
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
        var newVariables = visitor.VisitAndConvert( Array.AsReadOnly( variables ), nameof( VisitChildren ) );
        var newInitialization = visitor.Visit( Initialization );
        var newTest = visitor.Visit( Test );
        var newIteration = visitor.Visit( Iteration );
        var newBody = visitor.Visit( Body );

        if ( newVariables.SequenceEqual( variables ) && newInitialization == Initialization && newTest == Test && newIteration == Iteration && newBody == Body )
            return this;

        return new ForExpression( newVariables, newInitialization, newTest, newIteration, newBody, BreakLabel, ContinueLabel );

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
