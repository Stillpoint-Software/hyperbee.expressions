using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Hyperbee.Collections;
using Hyperbee.Expressions.Internal;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices;

public interface IVoidResult; // Marker interface for void Task results
public delegate void MoveNextDelegate<in T>( T stateMachine ) where T : IAsyncStateMachine;

internal delegate AsyncLoweringInfo AsyncLoweringTransformer();

internal class AsyncStateMachineBuilder<TResult> : CoroutineStateMachineBuilder<TResult>
{
    private readonly ExpressionRuntimeOptions _options;

    protected static class FieldName
    {
        // special names to prevent collisions with user identifiers

        public const string Constants = "__constants<>";
        public const string FinalResult = "__final<>";
        public const string MoveNextDelegate = "__moveNextDelegate<>";
    }

    private static readonly Type BaseType = typeof( AsyncStateMachineBase<TResult> );

    // Looked up once per result type, because every block needs them

    private static class Members
    {
        public static readonly FieldInfo State = BaseType.GetField( nameof( AsyncStateMachineBase<TResult>.__state ) )!;
        public static readonly MethodInfo Start = BaseType.GetMethod( nameof( AsyncStateMachineBase<TResult>.Start ) )!;
        public static readonly MethodInfo Complete = BaseType.GetMethod( nameof( AsyncStateMachineBase<TResult>.Complete ) )!;
        public static readonly MethodInfo Fail = BaseType.GetMethod( nameof( AsyncStateMachineBase<TResult>.Fail ) )!;
    }

    protected override Type MachineBaseType => BaseType;
    protected override ModuleKind Kind => ModuleKind.Async;

    public AsyncStateMachineBuilder( ModuleBuilder moduleBuilder, string typeName, ExpressionRuntimeOptions options )
        : base( moduleBuilder, options.ModuleBuilderProvider, typeName )
    {
        _options = options;
    }

    public Expression CreateStateMachine( AsyncLoweringTransformer loweringTransformer, int id, ExternVariables externVariables = null, bool canEmitIntoType = false )
    {
        ThrowIf.Null( loweringTransformer, nameof( loweringTransformer ) );

        return BuildStateMachine( () => loweringTransformer(), id, externVariables, canEmitIntoType );
    }

    /// <summary>
    /// Creates the machine, starts it, and yields its task.
    /// </summary>
    protected override Expression BuildStartExpression(
        int id,
        StateMachineContext context,
        Type stateMachineType,
        List<FieldAssignment> assignments )
    {
        // Conceptually:
        //
        // var stateMachine = new StateMachine();
        //
        // stateMachine.<extern_fields> = <extern_fields>;
        //
        // return stateMachine.Start();

        var stateMachineVariable = Variable( stateMachineType, $"stateMachine<{id}>" );

        var bodyExpression = new List<Expression> { Assign( stateMachineVariable, New( stateMachineType ) ) };

        for ( var index = 0; index < assignments.Count; index++ )
            bodyExpression.Add( assignments[index]( stateMachineVariable, stateMachineType ) );

        if ( context.ExternVariables != null )
        {
            // copy the enclosing variables into their fields before the machine starts
            bodyExpression.AddRange( context.ExternVariables.AssignFields( stateMachineVariable, stateMachineType ) );
        }

        bodyExpression.Add( Call( stateMachineVariable, Members.Start ) );

        return Block( [stateMachineVariable], bodyExpression );
    }

    protected override Type BuildWithEmittedMoveNext( int id, StateMachineContext context, ICoroutineMethodBuilder methodBuilder, out List<FieldAssignment> assignments )
    {
        // Conceptually:
        //
        // class StateMachine : AsyncStateMachineBase<TResult>
        // {
        //     public object[] __constants<>;
        //     public override void MoveNext() { ... }
        // }
        //
        // The body is emitted before CreateType(), so it is written against the open type
        // and reaches its own fields through the builders.

        var typeBuilder = ModuleBuilder.DefineType( TypeName, TypeAttributes.Public, BaseType );

        var constantsFieldBuilder = typeBuilder.DefineField( FieldName.Constants, typeof( object[] ), FieldAttributes.Public );

        var hoisted = HoistedVariables.DefineFields(
            typeBuilder,
            context.LoweringInfo.ScopedVariables,
            FieldName.Constants
        );

        context.ExternVariables?.DefineFields( typeBuilder );
        context.VariableFields = HoistedVariables.AsFields( hoisted );

        var finalResultFieldBuilder = hoisted.Values.FirstOrDefault( field => field.Name == FieldName.FinalResult );

        var moveNextMethod = DefineMoveNext( typeBuilder );

        // The body's first parameter is the instance, so it maps to IL arg 0.

        var stateMachine = Parameter( typeBuilder, $"sm<{id}>" );

        var body = CreateMoveNextBodyExpression(
            context,
            stateMachine,
            Field( stateMachine, finalResultFieldBuilder! ) );

        RequireClosedBody( stateMachine, body );

        var constants = methodBuilder.Emit( [stateMachine], body, typeof( void ), moveNextMethod, constantsFieldBuilder );

        assignments = [];

        if ( constants.Length > 0 )
        {
            assignments.Add( ( stateMachineVariable, stateMachineType ) =>
                Assign( Field( stateMachineVariable, stateMachineType.GetField( FieldName.Constants )! ), Constant( constants ) ) );
        }

        return typeBuilder.CreateType();
    }

    protected override Type BuildWithDelegateMoveNext( int id, StateMachineContext context, out List<FieldAssignment> assignments )
    {
        // Conceptually:
        //
        // var stateMachine = new StateMachine();
        //
        // stateMachine.__moveNextDelegate<> = (StateMachine sm) => { ... }
        //
        // return stateMachine.Start();

        var stateMachineType = CreateStateMachineType( context, out var fields );
        var delegateType = typeof( MoveNextDelegate<> ).MakeGenericType( stateMachineType );
        var moveNextExpression = CreateMoveNextBody( id, context, stateMachineType, fields, delegateType );

        // Compiler choice flows through the ambient context (CoroutineBuilderContext.Current),
        // never through ExpressionRuntimeOptions. Null ambient = System compiler handles MoveNext
        // in the outer compilation context, preserving closure-based variable sharing.
        // Non-null ambient = pre-compile the lambda and embed as a Constant.
        //
        // A body that reads a variable from the enclosing expression cannot be pre-compiled:
        // compiled on its own it would lose the variable. Emit it inline instead, so the
        // enclosing compiler shares the variable through its own closure mechanism. The
        // ambient builder still compiles it, as a nested lambda of that compilation.
        var coroutineBuilder = CoroutineBuilderContext.Current;
        Expression moveNextDelegate = coroutineBuilder == null || FreeVariableScanner.HasFreeVariables( moveNextExpression )
            ? moveNextExpression
            : Constant( coroutineBuilder.Create( moveNextExpression ), delegateType );

        assignments =
        [
            ( stateMachineVariable, stateMachineType ) =>
                Assign( Field( stateMachineVariable, stateMachineType.GetField( FieldName.MoveNextDelegate )! ), moveNextDelegate )
        ];

        return stateMachineType;
    }

    private Type CreateStateMachineType( StateMachineContext context, out FieldInfo[] fields )
    {
        var typeBuilder = ModuleBuilder.DefineType( TypeName, TypeAttributes.Public, BaseType );

        // Define: fields

        var moveNextDelegateType = typeof( MoveNextDelegate<> ).MakeGenericType( typeBuilder );

        var moveNextDelegateField = typeBuilder.DefineField(
            FieldName.MoveNextDelegate,
            moveNextDelegateType,
            FieldAttributes.Public );

        // local variables in the current scope for this state-machine

        var fieldNames = HoistedVariables.DefineFields(
            typeBuilder,
            context.LoweringInfo.ScopedVariables,
            FieldName.MoveNextDelegate
        );

        // variables the body reads from the enclosing scope travel by field, so the body
        // itself stays closed and can be compiled once

        context.ExternVariables?.DefineFields( typeBuilder );

        // Define: methods

        ImplementMoveNext( typeBuilder, moveNextDelegateField, moveNextDelegateType );

        // Close the type builder
        var stateMachineType = typeBuilder.CreateType();

        fields = [.. stateMachineType.GetFields( BindingFlags.Instance | BindingFlags.Public )];

        context.VariableFields = HoistedVariables.MapFields( fieldNames, fields );

        return stateMachineType;
    }

    // --- Implementation methods ---

    // Overrides the one of the base type, which has the same name and signature

    private static MethodBuilder DefineMoveNext( TypeBuilder typeBuilder ) => typeBuilder.DefineMethod(
        nameof( AsyncStateMachineBase<TResult>.MoveNext ),
        MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig,
        typeof( void ),
        Type.EmptyTypes );

    private static void ImplementMoveNext( TypeBuilder typeBuilder, FieldBuilder moveNextDelegateField, Type moveNextDelegateType )
    {
        // public override void MoveNext()
        // {
        //    __moveNextDelegate<>( this );
        // }

        var ilGenerator = DefineMoveNext( typeBuilder ).GetILGenerator();

        ilGenerator.Emit( OpCodes.Ldarg_0 );
        ilGenerator.Emit( OpCodes.Ldfld, moveNextDelegateField );
        ilGenerator.Emit( OpCodes.Ldarg_0 );

        var openInvokeMethod = typeof( MoveNextDelegate<> ).GetMethod( "Invoke" )!;
        var invokeMethod = TypeBuilder.GetMethod( moveNextDelegateType, openInvokeMethod );

        ilGenerator.Emit( OpCodes.Callvirt, invokeMethod );
        ilGenerator.Emit( OpCodes.Ret );
    }

    private static LambdaExpression CreateMoveNextBody(
        int id,
        StateMachineContext context,
        Type stateMachineType,
        FieldInfo[] fields,
        Type lambdaType = null
    )
    {
        // Set context state-machine-info

        var stateMachine = Parameter( stateMachineType, $"sm<{id}>" );

        var finalResultField = Field( stateMachine, Array.Find( fields, f => f.Name == FieldName.FinalResult )! );

        var body = CreateMoveNextBodyExpression( context, stateMachine, finalResultField );

        return lambdaType != null
            ? Lambda( lambdaType, body, stateMachine )
            : Lambda( body, stateMachine );
    }

    private static Expression CreateMoveNextBodyExpression(
        StateMachineContext context,
        ParameterExpression stateMachine,
        MemberExpression finalResultField )
    {
        // The body reads the state once, and then changes only its own copy

        var state = Variable( typeof( int ), "state" );

        var exitLabel = Label( "ST_EXIT" );

        context.StateMachineInfo = new AsyncStateMachineInfo(
            stateMachine,
            exitLabel,
            state,
            finalResultField
        );

        var exceptionParam = Parameter( typeof( Exception ), "ex" );

        var body = Block(
            TryCatch(
                Block(
                    typeof( void ),
                    [state, .. context.LoweringInfo.Locals],
                    [
                        Assign( state, Field( stateMachine, Members.State ) ),
                        .. CreateBody( context, Call( stateMachine, Members.Complete, finalResultField ) )
                    ]
                ),
                Catch(
                    exceptionParam,
                    Call( stateMachine, Members.Fail, exceptionParam )
                )
            ),
            Label( exitLabel )
        );

        // The body is already closed: the hoisting pass turned each enclosing variable into
        // a read of the field that carries it.

        return body;
    }

}

public static class AsyncStateMachineBuilder
{
    private static readonly MethodInfo BuildStateMachineMethod;
    private static int __id;

    const string StateMachineTypeName = "StateMachine";

    static AsyncStateMachineBuilder()
    {
        BuildStateMachineMethod = typeof( AsyncStateMachineBuilder )
            .GetMethods( BindingFlags.NonPublic | BindingFlags.Static )
            .First( method => method.Name == nameof( Create ) && method.IsGenericMethod );
    }

    // Bound once per result type. Invoking the generic method reflectively instead cost an
    // object[] and a boxed bool on every compile, and wrapped every lowering failure in a
    // TargetInvocationException that had to be unwrapped again.

    private delegate Expression CreateStateMachineDelegate(
        AsyncLoweringTransformer loweringTransformer,
        ExpressionRuntimeOptions options,
        ExternVariables externVariables,
        bool canEmitIntoType );

    private static readonly UnloadableCache<Type, CreateStateMachineDelegate> CreateByResultType = new();

    internal static Expression Create( Type resultType, AsyncLoweringTransformer loweringTransformer, ExpressionRuntimeOptions options = null, ExternVariables externVariables = null, bool canEmitIntoType = false )
    {
        if ( resultType == typeof( void ) )
            resultType = typeof( IVoidResult );

        var create = CreateByResultType.GetOrAdd( resultType, resultType.IsCollectible, static type =>
            BuildStateMachineMethod
                .MakeGenericMethod( type )
                .CreateDelegate<CreateStateMachineDelegate>() );

        return create( loweringTransformer, options, externVariables, canEmitIntoType );
    }

    internal static Expression Create<TResult>( AsyncLoweringTransformer loweringTransformer, ExpressionRuntimeOptions options = null, ExternVariables externVariables = null, bool canEmitIntoType = false )
    {
        options ??= new ExpressionRuntimeOptions();

        var typeId = Interlocked.Increment( ref __id );
        var typeName = $"{StateMachineTypeName}{typeId}";

        // A compiler that saves its output names the module. Otherwise the options do.
        var moduleBuilder = ( CoroutineBuilderContext.Current as ICoroutineModuleProvider )?.Module
            ?? options.ModuleBuilderProvider.GetModuleBuilder( ModuleKind.Async );

        var stateMachineBuilder = new AsyncStateMachineBuilder<TResult>( moduleBuilder, typeName, options );
        var stateMachineExpression = stateMachineBuilder.CreateStateMachine( loweringTransformer, __id, externVariables, canEmitIntoType );

        if ( options.SourceHandler != null )
        {
            var debugView = ExpressionDebugView.Get( stateMachineExpression );
            options.SourceHandler( debugView );
        }

        return stateMachineExpression; // the-best expression breakpoint ever
    }
}

