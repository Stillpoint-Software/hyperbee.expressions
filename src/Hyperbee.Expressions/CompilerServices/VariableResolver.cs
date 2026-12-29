using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Hyperbee.Collections;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices;

internal sealed class VariableResolver : DeepVisitor
{
    private static class VariableName
    {
        // use special names to prevent collisions
        [MethodImpl( MethodImplOptions.AggressiveInlining )]
        public static string Awaiter( int stateId, ref int variableId ) => $"__awaiter<{stateId}_{variableId++}>";

        [MethodImpl( MethodImplOptions.AggressiveInlining )]
        public static string Result( int stateId, ref int variableId ) => $"__result<{stateId}_{variableId++}>";

        [MethodImpl( MethodImplOptions.AggressiveInlining )]
        public static string Try( int stateId ) => $"__try<{stateId}>";

        [MethodImpl( MethodImplOptions.AggressiveInlining )]
        public static string Exception( int stateId ) => $"__ex<{stateId}>";

        [MethodImpl( MethodImplOptions.AggressiveInlining )]
        public static string Variable( string name, int stateId, ref int variableId ) => $"__{name}<{stateId}_{variableId++}>";

        public const string FinalResult = "__final<>";
    }

    private const int InitialCapacity = 8;

    private int _variableId;

    private readonly StateContext _states;

    private readonly Dictionary<Type, ParameterExpression> _awaiters = new( InitialCapacity );

    private readonly Dictionary<LabelTarget, Expression> _labels = [];
    private Dictionary<AsyncBlockExpression, AsyncBlockExpression> _nested;
    private readonly LinkedDictionary<ParameterExpression, ParameterExpression> _scopedVariables;

    public VariableResolver(
        ParameterExpression[] variables,
        LinkedDictionary<ParameterExpression, ParameterExpression> scopedVariables,
        StateContext states )
    {
        _scopedVariables = scopedVariables ?? [];
        _states = states;

        // initialize the scoped variables with the local variables
        var scoped = new KeyValuePair<ParameterExpression, ParameterExpression>[variables.Length];

        for ( var index = 0; index < variables.Length; index++ )
        {
            scoped[index] = new KeyValuePair<ParameterExpression, ParameterExpression>(
                variables[index],
                CreateParameter( variables[index] ) );
        }

        _scopedVariables.Push( scoped );
    }

    // Variables

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public void AddLocalVariables( IEnumerable<ParameterExpression> variables )
    {
        foreach ( var variable in variables )
        {
            AddLocalVariable( variable );
        }
    }

    // Map a user variable to a uniquely named scoped variable.
    //
    // Distinct ParameterExpression instances may share the same name, and a name may be
    // null. Scoped variables become state-machine fields, so they must be renamed to
    // guarantee that distinct instances stay distinct.

    public ParameterExpression AddLocalVariable( ParameterExpression variable )
    {
        if ( _scopedVariables.TryGetValue( variable, out var existing ) )
            return existing;

        var scoped = CreateParameter( variable );
        _scopedVariables[variable] = scoped;

        return scoped;
    }

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public Expression GetResultVariable( Expression node, int stateId )
    {
        if ( node.Type == typeof( void ) )
            return null;

        return AddVariable( Parameter( node.Type, VariableName.Result( stateId, ref _variableId ) ) );
    }

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public Expression GetAwaiterVariable( Type type, int stateId )
    {
        if ( _awaiters.TryGetValue( type, out var awaiter ) )
            return awaiter;

        awaiter = AddVariable( Variable( type, VariableName.Awaiter( stateId, ref _variableId ) ) );
        _awaiters[type] = awaiter;

        return awaiter; //AddVariable( awaiter );
    }

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public Expression GetTryVariable( int stateId )
    {
        return AddVariable( Variable( typeof( int ), VariableName.Try( stateId ) ) );
    }

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public Expression GetExceptionVariable( int stateId )
    {
        return AddVariable( Variable( typeof( ExceptionDispatchInfo ), VariableName.Exception( stateId ) ) );
    }

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    public ParameterExpression GetFinalResult( Type type )
    {
        return AddVariable( Variable( type, VariableName.FinalResult ) );
    }

    // Resolver

    public Expression Resolve( Expression node )
    {
        return Visit( node );
    }

    internal void ResolveLabel( LabelTarget targetLabel, LabelTarget nodeLabel )
    {
        if ( targetLabel != null )
            _labels[targetLabel] = Goto( nodeLabel );
    }

    internal bool TryResolveLabel( GotoExpression node, out Expression label )
    {
        return _labels.TryGetValue( node.Target, out label );
    }

    protected override Expression VisitParameter( ParameterExpression node )
    {
        if ( _scopedVariables.TryGetValue( node, out var updatedParameter ) )
            return updatedParameter;

        return base.VisitParameter( node );
    }

    protected override Expression VisitExtension( Expression node )
    {
        if ( node is AsyncBlockExpression asyncBlockExpression )
            node = ResolveNested( asyncBlockExpression );

        return ExtensionReducer.CanReduce( node ) ? Visit( node.Reduce() ) : base.VisitExtension( node );
    }

    private AsyncBlockExpression ResolveNested( AsyncBlockExpression node )
    {
        // A block that is used twice gets one copy, or its state machine would be built twice

        if ( _nested != null && _nested.TryGetValue( node, out var resolved ) )
            return resolved;

        return (_nested ??= [])[node] = node.WithScopedVariables( _scopedVariables );
    }

    protected override Expression VisitLabel( LabelExpression node )
    {
        if ( _labels.TryGetValue( node.Target, out var label ) )
            return label;

        return base.VisitLabel( node );
    }

    protected override Expression VisitGoto( GotoExpression node )
    {
        if ( _labels.TryGetValue( node.Target, out var label ) )
            return label;

        return base.VisitGoto( node );
    }

    // helpers

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    private ParameterExpression CreateParameter( ParameterExpression parameter )
    {
        return Parameter( parameter.Type, VariableName.Variable( parameter.Name, _states.TailState.StateId, ref _variableId ) );
    }

    [MethodImpl( MethodImplOptions.AggressiveInlining )]
    private ParameterExpression AddVariable( ParameterExpression variable )
    {
        if ( _scopedVariables.TryGetValue( variable, out var existingVariable ) )
            return existingVariable;

        _scopedVariables[variable] = variable;
        return variable;
    }
}
