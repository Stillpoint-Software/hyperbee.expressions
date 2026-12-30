using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// Base for generated async state machines. Carries what is the same for every one of them, so a
/// generated type defines only its own fields and <see cref="MoveNext"/>.
/// </summary>
/// <remarks>
/// <para>
/// Defining these members on each type, and finding them again on the finished one, was a large part
/// of the cost of compiling a small <c>BlockAsync</c>.
/// </para>
/// <para>
/// So was using them. .NET makes a new reference each time that emitted code names a member of another
/// type, also when it is the same one, and those of a generic type cost the most. So each step here
/// takes one call from the body, and the body doesn't read or write these fields more than it has to.
/// </para>
/// <para>
/// Public because generated types derive from it and emitted code reaches these members
/// directly. Not intended for use from source.
/// </para>
/// </remarks>
[EditorBrowsable( EditorBrowsableState.Never )]
public abstract class AsyncStateMachineBase<TResult> : IAsyncStateMachine
{
    private const int FinishedState = -2;

    // A mutable struct, so it can't be readonly

    private AsyncTaskMethodBuilder<TResult> _builder = AsyncTaskMethodBuilder<TResult>.Create();

    /// <summary>
    /// Where <see cref="MoveNext"/> continues. Negative values are not states: -1 before the machine
    /// first waits, and -2 once it has finished.
    /// </summary>
    public int __state = -1;

    /// <summary>
    /// Advances the machine. Generated types override this with the lowered body.
    /// </summary>
    public abstract void MoveNext();

    /// <summary>
    /// Runs the machine up to where it first waits, and returns its task.
    /// </summary>
    public Task<TResult> Start()
    {
        var machine = this;
        _builder.Start( ref machine );

        return _builder.Task;
    }

    /// <summary>Ends the machine with a result.</summary>
    public void Complete( TResult result )
    {
        __state = FinishedState;
        _builder.SetResult( result );
    }

    /// <summary>Ends the machine with an exception.</summary>
    public void Fail( Exception exception )
    {
        __state = FinishedState;
        _builder.SetException( exception );
    }

    // Each takes the awaiter by value. The machine can resume on another thread and store its next
    // awaiter before the call returns, and the interpreter writes an argument that was passed by
    // reference back to where it came from.

    /// <summary>Continues the machine at a state once the awaiter has completed.</summary>
    public void Suspend<TAwaiter>( TAwaiter awaiter, int state ) where TAwaiter : ICriticalNotifyCompletion
    {
        __state = state;

        var machine = this;
        _builder.AwaitUnsafeOnCompleted( ref awaiter, ref machine );
    }

    /// <summary>
    /// As <see cref="Suspend{TAwaiter}"/>, but returns false without waiting when the awaiter has completed.
    /// </summary>
    public bool TrySuspendTask( ConfiguredTaskAwaitable.ConfiguredTaskAwaiter awaiter, int state )
    {
        if ( awaiter.IsCompleted )
            return false;

        Suspend( awaiter, state );
        return true;
    }

    /// <inheritdoc cref="TrySuspendTask"/>
    public bool TrySuspendTaskResult<T>( ConfiguredTaskAwaitable<T>.ConfiguredTaskAwaiter awaiter, int state )
    {
        if ( awaiter.IsCompleted )
            return false;

        Suspend( awaiter, state );
        return true;
    }

    /// <inheritdoc cref="TrySuspendTask"/>
    public bool TrySuspendValueTask( ConfiguredValueTaskAwaitable.ConfiguredValueTaskAwaiter awaiter, int state )
    {
        if ( awaiter.IsCompleted )
            return false;

        Suspend( awaiter, state );
        return true;
    }

    /// <inheritdoc cref="TrySuspendTask"/>
    public bool TrySuspendValueTaskResult<T>( ConfiguredValueTaskAwaitable<T>.ConfiguredValueTaskAwaiter awaiter, int state )
    {
        if ( awaiter.IsCompleted )
            return false;

        Suspend( awaiter, state );
        return true;
    }

    void IAsyncStateMachine.SetStateMachine( IAsyncStateMachine stateMachine ) => _builder.SetStateMachine( stateMachine );
}
