using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.Internal;
using static System.Linq.Expressions.Expression;
using Machine = Hyperbee.Expressions.CompilerServices.AsyncStateMachineBase<object>;

namespace Hyperbee.Expressions.CompilerServices.Transitions;

internal class AwaitTransition : Transition
{
    public Expression AwaiterVariable { get; set; }
    public Expression ResultVariable { get; set; }
    public StateNode TargetNode { get; set; }
    public AwaitBinder AwaitBinder { get; set; }
    public LabelTarget ResumeLabel { get; internal set; }
    public Expression Target { get; internal set; }
    public bool ConfigureAwait { get; set; }
    public int StateId { get; internal set; }

    internal override StateNode FallThroughNode => TargetNode;

    public override void AddExpressions( List<Expression> expressions, StateMachineContext context )
    {
        if ( context.StateMachineInfo is not AsyncStateMachineInfo stateMachineInfo )
            throw new ArgumentException( "Invalid State Machine" );


        base.AddExpressions( expressions, context );
        expressions.AddRange( Expressions() );
        return;

        List<Expression> Expressions()
        {
            var getAwaiterMethod = AwaitBinder.GetAwaiterMethod;
            var source = stateMachineInfo;

#if FAST_COMPILER
            // FEC: Use local variable for ref Target.
            //
            // Directly using ref Target as a param (e.g. Call(.., ref Target))
            // results in an Invalid Program Exception.
            //
            // Use a local variable as workaround.

            var target = Variable( Target.Type, "awaiter" );
#else
            var target = Target;
#endif

            var getAwaiterCall = getAwaiterMethod.IsStatic
                ? Call( getAwaiterMethod, target, Constant( ConfigureAwait ) )
                : Call( Constant( AwaitBinder ), getAwaiterMethod, target, Constant( ConfigureAwait ) );

            var getAwaiter = Assign( AwaiterVariable, getAwaiterCall );

            // The resume label is directly in the body, not in a block of its own. A compiler then
            // knows at once that the jumps to it are valid, and need not walk the body to check them.

            var body = new List<Expression>
            {
#if FAST_COMPILER
                Block( [target], Assign( target, Target ), getAwaiter ),
#else
                getAwaiter,
#endif
                IfThen( Suspend(), Return( source.ExitLabel ) ),
                Label( ResumeLabel )
            };

            var getResultMethod = AwaitBinder.GetResultMethod;

            var getResultCall = getResultMethod.IsStatic
                ? Call( getResultMethod, AwaiterVariable )
                : Call( Constant( AwaitBinder ), getResultMethod, AwaiterVariable );

            if ( ResultVariable == null )
            {
                var transition = GotoOrFallThrough( context.StateNode.StateOrder, TargetNode );

                if ( transition == Empty() )
                {
                    body.Add( getResultCall );
                }
                else
                {
                    body.Add( getResultCall );
                    body.Add( transition );
                }
            }
            else
            {
                body.Add( Assign( ResultVariable, getResultCall ) );
                body.Add( GotoOrFallThrough( context.StateNode.StateOrder, TargetNode ) );
            }

            return body;
        }

        // Whether the machine has to wait. If so, the awaiter continues it at this state.

        Expression Suspend()
        {
            var machine = stateMachineInfo.StateMachine;
            var (method, checksCompleted) = SuspendMethod( machine.Type.BaseType, AwaiterVariable.Type );
            var suspend = Call( machine, method, AwaiterVariable, Constant( StateId ) );

            return checksCompleted
                ? suspend
                : AndAlso( IsFalse( Property( AwaiterVariable, "IsCompleted" ) ), Block( suspend, Constant( true ) ) );
        }
    }

    // Cached because this runs once per await. The awaiters of tasks have a method that also checks if
    // they have completed, which saves the body a call. Types that can be unloaded are not
    // cached, because the cache would keep them loaded.

    private static readonly ConcurrentDictionary<(Type Machine, Type Awaiter), SuspendCall> SuspendMethods = new();

    private sealed record SuspendCall( MethodInfo Method, bool ChecksCompleted );

    private static SuspendCall SuspendMethod( Type machineType, Type awaiterType ) =>
        machineType.IsCollectible || awaiterType.IsCollectible
            ? FindSuspendMethod( machineType, awaiterType )
            : SuspendMethods.GetOrAdd( (machineType, awaiterType), static key => FindSuspendMethod( key.Machine, key.Awaiter ) );

    private static SuspendCall FindSuspendMethod( Type machineType, Type awaiterType )
    {
        var definition = awaiterType.IsGenericType ? awaiterType.GetGenericTypeDefinition() : awaiterType;

        var name =
            definition == typeof( ConfiguredTaskAwaitable.ConfiguredTaskAwaiter ) ? nameof( Machine.TrySuspendTask ) :
            definition == typeof( ConfiguredTaskAwaitable<>.ConfiguredTaskAwaiter ) ? nameof( Machine.TrySuspendTaskResult ) :
            definition == typeof( ConfiguredValueTaskAwaitable.ConfiguredValueTaskAwaiter ) ? nameof( Machine.TrySuspendValueTask ) :
            definition == typeof( ConfiguredValueTaskAwaitable<>.ConfiguredValueTaskAwaiter ) ? nameof( Machine.TrySuspendValueTaskResult ) :
            nameof( Machine.Suspend );

        var method = machineType.GetMethod( name )!;
        var isCustom = name == nameof( Machine.Suspend );

        if ( method.IsGenericMethodDefinition )
            method = method.MakeGenericMethod( isCustom ? awaiterType : awaiterType.GetGenericArguments()[0] );

        return new SuspendCall( method, !isCustom );
    }

    internal override void Optimize( HashSet<LabelTarget> references )
    {
        TargetNode = OptimizeGotos( TargetNode );
        references.Add( TargetNode.NodeLabel );
    }
}
