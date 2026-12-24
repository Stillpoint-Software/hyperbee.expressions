using System.ComponentModel;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Hyperbee.Expressions.CompilerServices;

internal delegate TAwaiter AwaitBinderGetAwaiterDelegate<TAwaitable, out TAwaiter>( ref TAwaitable awaitable, bool configureAwait );
internal delegate TResult AwaitBinderGetResultDelegate<TAwaiter, out TResult>( ref TAwaiter awaiter );

/// <summary>
/// Binds an awaitable to the operations a coroutine body needs. Public because that body is
/// emitted code and reaches these directly; not intended for use from source.
/// </summary>
[EditorBrowsable( EditorBrowsableState.Never )]
public class AwaitBinder : IRecreatableConstant
{
    public Type TargetType { get; }
    public MethodInfo WaitMethod { get; }
    public MethodInfo GetAwaiterMethod { get; }
    public MethodInfo GetResultMethod { get; }

    private Delegate GetAwaiterImplDelegate { get; }
    private Delegate GetResultImplDelegate { get; }

    internal AwaitBinder(
        Type targetType,
        MethodInfo waitMethod,
        MethodInfo getAwaiterMethod,
        MethodInfo getResultMethod,
        Delegate getAwaiterImplDelegate = null,
        Delegate getResultImplDelegate = null )
    {
        TargetType = targetType;
        WaitMethod = waitMethod;
        GetAwaiterMethod = getAwaiterMethod;
        GetResultMethod = getResultMethod;
        GetAwaiterImplDelegate = getAwaiterImplDelegate;
        GetResultImplDelegate = getResultImplDelegate;

        // Pre-jit methods and delegates
        // This saves a little time when the methods are executed for the first time

        RuntimeHelpers.PrepareMethod( WaitMethod.MethodHandle );
        RuntimeHelpers.PrepareMethod( GetAwaiterMethod.MethodHandle );
        RuntimeHelpers.PrepareMethod( GetResultMethod.MethodHandle );

        if ( getAwaiterImplDelegate != null )
            RuntimeHelpers.PrepareDelegate( getAwaiterImplDelegate );

        if ( getResultImplDelegate != null )
            RuntimeHelpers.PrepareDelegate( getResultImplDelegate );
    }

    /// <summary>Gets the binder for an awaitable type. Saved code calls this.</summary>
    public static AwaitBinder ForType( Type targetType ) => AwaitBinderFactory.GetOrCreate( targetType );

    Expression IRecreatableConstant.ToExpression() =>
        Expression.Call( typeof( AwaitBinder ), nameof( ForType ), null, Expression.Constant( TargetType, typeof( Type ) ) );

    // Wait methods

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public void Wait<TAwaitable, TAwaiter>( ref TAwaitable awaitable, bool configureAwait )
    {
        switch ( awaitable )
        {
            case Task task:
                task.ConfigureAwait( configureAwait ).GetAwaiter().GetResult();
                return;

            case ValueTask valueTask:
                valueTask.ConfigureAwait( configureAwait ).GetAwaiter().GetResult();
                return;

            default:
                var awaiter = GetAwaiter<TAwaitable, TAwaiter>( ref awaitable, configureAwait );
                GetResult( ref awaiter );
                break;
        }
    }

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public TResult WaitResult<TAwaitable, TAwaiter, TResult>( ref TAwaitable awaitable, bool configureAwait )
    {
        switch ( awaitable )
        {
            case Task<TResult> task:
                return task.ConfigureAwait( configureAwait ).GetAwaiter().GetResult();

            case ValueTask<TResult> valueTask:
                return valueTask.ConfigureAwait( configureAwait ).GetAwaiter().GetResult();

            default:
                var awaiter = GetAwaiter<TAwaitable, TAwaiter>( ref awaitable, configureAwait );
                return GetResult<TAwaiter, TResult>( ref awaiter );
        }
    }

    // GetAwaiter methods

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public static ConfiguredTaskAwaitable.ConfiguredTaskAwaiter GetAwaiter( ref Task task, bool configureAwait )
    {
        return task.ConfigureAwait( configureAwait ).GetAwaiter();
    }

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public static ConfiguredValueTaskAwaitable.ConfiguredValueTaskAwaiter GetAwaiter( ref ValueTask valueTask, bool configureAwait )
    {
        return valueTask.ConfigureAwait( configureAwait ).GetAwaiter();
    }

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public static ConfiguredTaskAwaitable<TResult>.ConfiguredTaskAwaiter GetAwaiter<TResult>( ref Task<TResult> task, bool configureAwait )
    {
        return task.ConfigureAwait( configureAwait ).GetAwaiter();
    }

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public static ConfiguredValueTaskAwaitable<TResult>.ConfiguredValueTaskAwaiter GetAwaiter<TResult>( ref ValueTask<TResult> valueTask, bool configureAwait )
    {
        return valueTask.ConfigureAwait( configureAwait ).GetAwaiter();
    }

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public TAwaiter GetAwaiter<TAwaitable, TAwaiter>( ref TAwaitable awaitable, bool configureAwait )
    {
        if ( GetAwaiterImplDelegate == null )
            throw new InvalidOperationException( $"The {nameof( GetAwaiterImplDelegate )} is not set for {awaitable.GetType()}." );

        var getAwaiter = (AwaitBinderGetAwaiterDelegate<TAwaitable, TAwaiter>) GetAwaiterImplDelegate;
        return getAwaiter( ref awaitable, configureAwait );
    }

    // GetResult methods

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public static void GetResult( ref ConfiguredTaskAwaitable.ConfiguredTaskAwaiter awaiter ) => awaiter.GetResult();

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public static void GetResult( ref ConfiguredValueTaskAwaitable.ConfiguredValueTaskAwaiter awaiter ) => awaiter.GetResult();

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public void GetResult<TAwaiter>( ref TAwaiter awaiter )
    {
        if ( GetResultImplDelegate == null )
            throw new InvalidOperationException( $"The {nameof( GetResultImplDelegate )} is not set for {awaiter.GetType()}." );

        var getResult = (AwaitBinderGetResultDelegate<TAwaiter, IVoidResult>) GetResultImplDelegate;
        getResult( ref awaiter );
    }

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public static TResult GetResult<TResult>( ref ConfiguredTaskAwaitable<TResult>.ConfiguredTaskAwaiter awaiter ) => awaiter.GetResult();

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public static TResult GetResult<TResult>( ref ConfiguredValueTaskAwaitable<TResult>.ConfiguredValueTaskAwaiter awaiter ) => awaiter.GetResult();

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public TResult GetResult<TAwaiter, TResult>( ref TAwaiter awaiter )
    {
        if ( GetResultImplDelegate == null )
            throw new InvalidOperationException( $"The {nameof( GetResultImplDelegate )} is not set for {awaiter.GetType()}." );

        var getResult = (AwaitBinderGetResultDelegate<TAwaiter, TResult>) GetResultImplDelegate;
        var result = getResult( ref awaiter );

        return result;
    }
}
