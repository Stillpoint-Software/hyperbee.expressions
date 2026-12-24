using System.Linq.Expressions;
using static System.Linq.Expressions.Expression;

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

            // Get AwaitUnsafeOnCompleted( ref awaiter, ref state-machine ).
            //
            // A body emitted into the machine's own method is written while that type is
            // still under construction, and a generic method cannot be bound over an open
            // type. That case takes the overload where the machine is the interface.

            var openStateMachineType = source.StateMachine.Type is System.Reflection.Emit.TypeBuilder;

            var awaitUnsafeOnCompleted = AwaitUnsafeOnCompletedDefinition(
                    source.BuilderField.Type,
                    openStateMachineType ? 1 : 2 )
                .MakeGenericMethod( openStateMachineType
                    ? [AwaiterVariable.Type]
                    : [AwaiterVariable.Type, source.StateMachine.Type] );

            // A type that is being saved to a file can't list its interfaces until it is
            // finished, so the tree reaches the interface through object.

            Expression stateMachine = CoroutineBuilderContext.Current is ICoroutineModuleProvider
                ? Convert( Convert( source.StateMachine, typeof( object ) ), typeof( System.Runtime.CompilerServices.IAsyncStateMachine ) )
                : source.StateMachine;

            // The awaiter is passed by reference from a local, as C# does. The machine can resume on
            // another thread and store its next awaiter before this call returns, and the interpreter
            // then writes the argument back to where it came from.

            var registered = Variable( AwaiterVariable.Type, "registered" );

            var body = new List<Expression>
            {
#if FAST_COMPILER
                Assign( target, Target ),
#endif
                Assign(
                    AwaiterVariable,
                    getAwaiterCall
                ),
                IfThen(
                    IsFalse( Property( AwaiterVariable, "IsCompleted" ) ),
                    Block(
                        [registered],
                        Assign( source.StateField, Constant( StateId ) ),
                        Assign( registered, AwaiterVariable ),
                        Call(
                            source.BuilderField,
                            awaitUnsafeOnCompleted,
                            registered,
                            stateMachine
                        ),
                        Return( source.ExitLabel )
                    )
                ),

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

#if FAST_COMPILER
            return [
                Block(
                    [target],
                    body
                )
            ];
#else
            return body;
#endif
        }
    }

    // Cached because this runs once per await, and the lookup walks every method on the
    // builder type to find one of two overloads that never change.

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type, int), System.Reflection.MethodInfo> AwaitUnsafeOnCompletedCache = new();

    private static System.Reflection.MethodInfo AwaitUnsafeOnCompletedDefinition( Type builderType, int genericArgumentCount )
    {
        return AwaitUnsafeOnCompletedCache.GetOrAdd( (builderType, genericArgumentCount), static key =>
        {
            var methods = key.Item1.GetMethods();

            for ( var index = 0; index < methods.Length; index++ )
            {
                var method = methods[index];

                if ( method.Name == "AwaitUnsafeOnCompleted"
                    && method.IsGenericMethodDefinition
                    && method.GetGenericArguments().Length == key.Item2 )
                {
                    return method;
                }
            }

            throw new InvalidOperationException(
                $"{key.Item1} has no AwaitUnsafeOnCompleted with {key.Item2} generic arguments." );
        } );
    }

    internal override void Optimize( HashSet<LabelTarget> references )
    {
        TargetNode = OptimizeGotos( TargetNode );
        references.Add( TargetNode.NodeLabel );
    }
}
