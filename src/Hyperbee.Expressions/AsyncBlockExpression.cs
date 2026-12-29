using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq.Expressions;
using Hyperbee.Collections;
using Hyperbee.Expressions.CompilerServices;
using Hyperbee.Expressions.CompilerServices.Lowering;
using Hyperbee.Expressions.Internal;

namespace Hyperbee.Expressions;

[DebuggerTypeProxy( typeof( AsyncBlockExpressionDebuggerProxy ) )]
public class AsyncBlockExpression : Expression, ICoroutineBoundary
{
    private Expression _stateMachine;

    public ReadOnlyCollection<Expression> Expressions { get; }
    public ReadOnlyCollection<ParameterExpression> Variables { get; }
    public ExpressionRuntimeOptions RuntimeOptions { get; }

    internal LinkedDictionary<ParameterExpression, ParameterExpression> ScopedVariables { get; }

    public Expression Result => Expressions[^1];

    internal AsyncBlockExpression( ReadOnlyCollection<ParameterExpression> variables, ReadOnlyCollection<Expression> expressions, ExpressionRuntimeOptions options = null )
        : this( variables, expressions, null, options )
    {
    }

    internal AsyncBlockExpression(
        ReadOnlyCollection<ParameterExpression> variables,
        ReadOnlyCollection<Expression> expressions,
        LinkedDictionary<ParameterExpression, ParameterExpression> scopedVariables,
        ExpressionRuntimeOptions options = null
    )
    {
        if ( expressions == null || expressions.Count == 0 )
            throw new ArgumentException( $"{nameof( AsyncBlockExpression )} must contain at least one expression.", nameof( expressions ) );

        Variables = variables;
        Expressions = expressions;
        ScopedVariables = scopedVariables;
        RuntimeOptions = options;

        Type = GetTaskType( Result.Type );
    }

    /// <summary>
    /// Returns a block carrying the given variables and expressions, or this instance when
    /// both are unchanged. <see cref="ScopedVariables"/> is deliberately not carried over:
    /// the caller is rewriting the scope, so the old mapping no longer describes it.
    /// </summary>
    public Expression Update( ReadOnlyCollection<ParameterExpression> variables, ReadOnlyCollection<Expression> expressions )
    {
        if ( ReferenceEquals( variables, Variables ) && ReferenceEquals( expressions, Expressions ) )
            return this;

        return new AsyncBlockExpression( variables, expressions, RuntimeOptions );
    }

    // A copy, because the same block can be in more than one tree, or in one that two threads compile

    internal AsyncBlockExpression WithScopedVariables( LinkedDictionary<ParameterExpression, ParameterExpression> scopedVariables ) =>
        ReferenceEquals( scopedVariables, ScopedVariables )
            ? this
            : new AsyncBlockExpression( Variables, Expressions, scopedVariables, RuntimeOptions );

    public override bool CanReduce => true;

    public override ExpressionType NodeType => ExpressionType.Extension;

    public override Type Type { get; }

    public override Expression Reduce()
    {
        // Compiler choice flows through CoroutineBuilderContext.Current (ambient or global default),
        // not through RuntimeOptions. RuntimeOptions carries behavioral options only.
        // Two threads reducing the same node both build a state machine type, and whichever
        // loses publishes nothing -- but every caller has to see the same one, or a tree
        // rewritten against one machine ends up running another.

        // A machine built for a compiler that saves its output belongs to that compiler's
        // module, so it is not shared.

        var ownModule = CoroutineBuilderContext.Current is ICoroutineModuleProvider;

        if ( _stateMachine != null && !ownModule )
            return _stateMachine;

        var externVariables = ExternVariables.Create( Variables, Expressions, out var sharesOuterVariable );

        var stateMachine = AsyncStateMachineBuilder.Create(
            Result.Type,
            LoweringTransformer,
            RuntimeOptions,
            externVariables,
            ownModule || CanEmitIntoType( sharesOuterVariable ) );

        return ownModule
            ? stateMachine
            : Interlocked.CompareExchange( ref _stateMachine, stateMachine, null ) ?? stateMachine;
    }

    // A compiler that can do so may emit the body into the machine's own method, unless it reaches
    // a non-public member -- only a DynamicMethod is created with visibility checks skipped. The
    // scan is a full walk, so everything that is cheaper to check comes first. A body that shares a
    // variable with a lambda needs a closure, which a method of its own has not.

    private bool CanEmitIntoType( bool sharesOuterVariable ) =>
        (RuntimeOptions?.EmitMoveNextIntoType ?? true)
        && CoroutineBuilderContext.Current is ICoroutineMethodBuilder
        && !sharesOuterVariable
        && !VisibilityScanner.HasNonPublicReferences( Expressions )
        && !SharedVariableScanner.HasSharedVariables( Expressions );

    private AsyncLoweringInfo LoweringTransformer()
    {
        try
        {
            var visitor = new AsyncLoweringVisitor { Optimize = RuntimeOptions?.Optimize ?? true };

            return visitor.Transform(
                Result.Type,
                [.. Variables],
                [.. Expressions],
                ScopedVariables ?? []
            );
        }
        catch ( LoweringException ex )
        {
            throw new InvalidOperationException( $"Unable to lower {nameof( AsyncBlockExpression )}.", ex );
        }
    }

    protected override Expression VisitChildren( ExpressionVisitor visitor )
    {
        var (visitedVariables, visitedExpressions) = DeclaredScope.Visit( visitor, Variables, [.. Expressions] );
        var newVariables = Array.AsReadOnly( visitedVariables );
        var newExpressions = Array.AsReadOnly( visitedExpressions );

        if ( Compare( newVariables, Variables ) && Compare( newExpressions, Expressions ) )
            return this;

        return new AsyncBlockExpression( newVariables, newExpressions, ScopedVariables, RuntimeOptions );
    }

    internal static bool Compare<T>( ICollection<T> compare, IReadOnlyList<T> current )
        where T : class
    {
        if ( ReferenceEquals( compare, current ) )
            return true;

        if ( compare == null )
            return current.Count == 0;

        if ( compare.Count != current.Count )
            return false;

        using var comparand = compare.GetEnumerator();

        for ( var i = 0; i < current.Count; i++ )
        {
            comparand.MoveNext();

            if ( !ReferenceEquals( comparand.Current, current[i] ) )
                return false;
        }

        return true;
    }

    private static Type GetTaskType( Type resultType )
    {
        return resultType == typeof( void )
            ? typeof( Task )
            : typeof( Task<> ).MakeGenericType( resultType );
    }

    private class AsyncBlockExpressionDebuggerProxy( AsyncBlockExpression node )
    {
        public Expression StateMachine => node._stateMachine;

        public ReadOnlyCollection<Expression> Expressions => node.Expressions;
        public ReadOnlyCollection<ParameterExpression> Variables => node.Variables;
        public Expression Result => node.Result;
    }
}

public static partial class ExpressionExtensions
{
    public static AsyncBlockExpression BlockAsync( params Expression[] expressions )
    {
        return new AsyncBlockExpression( EmptyReadOnly<ParameterExpression>.Collection, new ReadOnlyCollection<Expression>( expressions ) );
    }

    public static AsyncBlockExpression BlockAsync( ParameterExpression[] variables, params Expression[] expressions )
    {
        return new AsyncBlockExpression( new ReadOnlyCollection<ParameterExpression>( variables ), new ReadOnlyCollection<Expression>( expressions ) );
    }

    public static AsyncBlockExpression BlockAsync( ReadOnlyCollection<Expression> expressions )
    {
        return new AsyncBlockExpression( EmptyReadOnly<ParameterExpression>.Collection, expressions );
    }

    public static AsyncBlockExpression BlockAsync( ReadOnlyCollection<ParameterExpression> variables, ReadOnlyCollection<Expression> expressions )
    {
        return new AsyncBlockExpression( variables, expressions );
    }

    public static AsyncBlockExpression BlockAsync( Expression[] expressions, ExpressionRuntimeOptions options )
    {
        return new AsyncBlockExpression( EmptyReadOnly<ParameterExpression>.Collection, new ReadOnlyCollection<Expression>( expressions ), options );
    }

    public static AsyncBlockExpression BlockAsync( ParameterExpression[] variables, Expression[] expressions, ExpressionRuntimeOptions options )
    {
        return new AsyncBlockExpression( new ReadOnlyCollection<ParameterExpression>( variables ), new ReadOnlyCollection<Expression>( expressions ), options );
    }

    public static AsyncBlockExpression BlockAsync( ReadOnlyCollection<Expression> expressions, ExpressionRuntimeOptions options )
    {
        return new AsyncBlockExpression( EmptyReadOnly<ParameterExpression>.Collection, expressions, options );
    }

    public static AsyncBlockExpression BlockAsync( ReadOnlyCollection<ParameterExpression> variables, ReadOnlyCollection<Expression> expressions, ExpressionRuntimeOptions options )
    {
        return new AsyncBlockExpression( variables, expressions, options );
    }
}
