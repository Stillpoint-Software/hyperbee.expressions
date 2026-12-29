using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.CompilerServices;
using Hyperbee.Expressions.Internal;

namespace Hyperbee.Expressions;

public static partial class ExpressionExtensions
{
    public static TResult Compile<TResult>(
        this Expression<TResult> expression,
        IServiceProvider serviceProvider,
        bool preferInterpretation = false )
    {
        ThrowIf.Null( serviceProvider, nameof( serviceProvider ) );

        return SetServiceProvider( expression, serviceProvider ) is Expression<TResult> replacedExpression
            ? replacedExpression.Compile( preferInterpretation )
            : throw new InvalidOperationException( "Failed to compile expression." );
    }

    public static Delegate Compile(
        this LambdaExpression expression,
        IServiceProvider serviceProvider,
        bool preferInterpretation = false )
    {
        ThrowIf.Null( serviceProvider, nameof( serviceProvider ) );

        return SetServiceProvider( expression, serviceProvider ) is LambdaExpression replacedExpression
            ? replacedExpression.Compile( preferInterpretation )
            : throw new InvalidOperationException( "Failed to compile expression." );
    }

    /// <summary>
    /// Compiles the lambda with a compiler of choice, and a service provider for the expressions in it
    /// that need one.
    /// </summary>
    public static TDelegate Compile<TDelegate>(
        this Expression<TDelegate> expression,
        IServiceProvider serviceProvider,
        IExpressionCompiler compiler ) where TDelegate : Delegate
    {
        ThrowIf.Null( serviceProvider, nameof( serviceProvider ) );
        ThrowIf.Null( compiler, nameof( compiler ) );

        return SetServiceProvider( expression, serviceProvider ) is Expression<TDelegate> replacedExpression
            ? compiler.Compile( replacedExpression )
            : throw new InvalidOperationException( "Failed to compile expression." );
    }

    /// <inheritdoc cref="Compile{TDelegate}(Expression{TDelegate},IServiceProvider,IExpressionCompiler)"/>
    public static Delegate Compile(
        this LambdaExpression expression,
        IServiceProvider serviceProvider,
        IExpressionCompiler compiler )
    {
        ThrowIf.Null( serviceProvider, nameof( serviceProvider ) );
        ThrowIf.Null( compiler, nameof( compiler ) );

        return SetServiceProvider( expression, serviceProvider ) is LambdaExpression replacedExpression
            ? compiler.Compile( replacedExpression )
            : throw new InvalidOperationException( "Failed to compile expression." );
    }

    // The last copy of each tree that has a block in it, so that compiling again with the same provider
    // reuses the state machine of the block, which takes most of the time

    private static readonly ConditionalWeakTable<LambdaExpression, ProvidedCopy> Copies = new();

    private sealed record ProvidedCopy( IServiceProvider ServiceProvider, Expression Expression );

    private static Expression SetServiceProvider( LambdaExpression expression, IServiceProvider serviceProvider )
    {
        if ( Copies.TryGetValue( expression, out var last ) && ReferenceEquals( last.ServiceProvider, serviceProvider ) )
            return last.Expression;

        var setter = new ServiceSetter( serviceProvider );
        var copy = setter.Visit( expression );

        if ( setter.HasCopiedBlock )
            Copies.AddOrUpdate( expression, new ProvidedCopy( serviceProvider, copy ) );

        return copy;
    }

    /// <summary>
    /// Makes a copy of a tree that uses a service provider.
    /// </summary>
    /// <remarks>
    /// The tree itself stays as it is, so it can be compiled again with another provider, also at the
    /// same time. The blocks around a copied expression are copied with it, so they do not reuse a
    /// state machine that was built for an earlier provider.
    /// </remarks>
    private class ServiceSetter( IServiceProvider serviceProvider ) : DeepVisitor
    {
        // Works for expressions that others wrote as well, which only have SetServiceProvider

        private static readonly Func<object, object> Copy = (Func<object, object>) typeof( object )
            .GetMethod( nameof( MemberwiseClone ), BindingFlags.Instance | BindingFlags.NonPublic )!
            .CreateDelegate( typeof( Func<object, object> ) );

        // An expression that is used twice gets one copy, or its state machine would be built twice

        private Dictionary<Expression, Expression> _copies;

        public bool HasCopiedBlock { get; private set; }

        protected override Expression VisitExtension( Expression node )
        {
            if ( _copies != null && _copies.TryGetValue( node, out var copy ) )
                return copy;

            var visited = base.VisitExtension( SetProvider( node ) ); // one can be inside another

            if ( !ReferenceEquals( visited, node ) )
            {
                (_copies ??= [])[node] = visited;
                HasCopiedBlock |= node is ICoroutineBoundary;
            }

            return visited;
        }

        private Expression SetProvider( Expression node )
        {
            if ( node is not IDependencyInjectionExpression
                || node is InjectExpression { HasOwnServiceProvider: true } or ConfigurationExpression { HasOwnConfiguration: true } )
            {
                return node;
            }

            var copy = Copy( node );
            ((IDependencyInjectionExpression) copy).SetServiceProvider( serviceProvider );

            return (Expression) copy;
        }
    }
}
