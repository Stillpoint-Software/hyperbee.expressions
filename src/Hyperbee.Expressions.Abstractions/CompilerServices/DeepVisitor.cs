using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// A visitor that follows a tree of any depth.
/// </summary>
/// <remarks>
/// <see cref="ExpressionVisitor"/> uses the stack for each level, so a sum of a few thousand terms
/// overflows it, which ends the process. .NET's compiler continues on another stack, and so does this.
/// Every visitor here should derive from it.
/// </remarks>
internal abstract class DeepVisitor : ExpressionVisitor
{
    // Checks at every node. A check that skips some visits can keep landing on the same small node
    // of each level, and never see the one that leads deeper.

    public override Expression Visit( Expression node ) =>
        StackGuard.HasRoom ? base.Visit( node ) : VisitOnNewStack( node );

    // Apart from Visit, which would otherwise allocate for the lambda at every node

    private Expression VisitOnNewStack( Expression node ) => StackGuard.Run( () => base.Visit( node ) );
}

/// <summary>
/// Continues a deep recursion on the stack of a new thread.
/// </summary>
internal static class StackGuard
{
    private const int StackSize = 16 * 1024 * 1024;

    /// <summary>True when the current stack has room for more calls.</summary>
    public static bool HasRoom => RuntimeHelpers.TryEnsureSufficientExecutionStack();

    /// <summary>Runs a function on a new stack, and waits for its result.</summary>
    public static T Run<T>( Func<T> function )
    {
        var result = default( T );
        ExceptionDispatchInfo failure = null;

        // Ambient state goes with the thread, unless the caller has suppressed that. The compiler
        // has to be the same one either way.

        var builder = CoroutineBuilderContext.Current;

        var thread = new Thread( () =>
        {
            try
            {
                using ( CoroutineBuilderContext.SetScope( builder ) )
                    result = function();
            }
            catch ( Exception ex )
            {
                failure = ExceptionDispatchInfo.Capture( ex );
            }
        }, StackSize )
        { IsBackground = true };

        thread.Start();
        thread.Join();

        failure?.Throw();
        return result;
    }
}
