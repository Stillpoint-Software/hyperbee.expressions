using System.ComponentModel;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// The variables of an <see cref="Expression.RuntimeVariables(ParameterExpression[])"/> node
/// when some of them have moved into fields or cells.
/// </summary>
/// <remarks>
/// The node takes only variables, so one that has moved is read and written by a pair of
/// lambdas instead. Those capture the object that holds it, never the variable, because
/// FastExpressionCompiler gives a lambda its own copy of what it captures. A variable that has
/// not moved stays in a node of its own.
/// </remarks>
[EditorBrowsable( EditorBrowsableState.Never )]
public sealed class HoistedRuntimeVariables : IRuntimeVariables
{
    private readonly IRuntimeVariables _remaining;
    private readonly int[] _indexes;
    private readonly Func<int, object> _get;
    private readonly Action<int, object> _set;

    /// <param name="remaining">The variables that have not moved.</param>
    /// <param name="indexes">For each variable, its index in <paramref name="remaining"/>, or -1 when it has moved.</param>
    /// <param name="get">Reads a variable that has moved.</param>
    /// <param name="set">Writes a variable that has moved.</param>
    public HoistedRuntimeVariables( IRuntimeVariables remaining, int[] indexes, Func<int, object> get, Action<int, object> set )
    {
        _remaining = remaining;
        _indexes = indexes;
        _get = get;
        _set = set;
    }

    public int Count => _indexes.Length;

    public object this[int index]
    {
        get => _indexes[index] < 0 ? _get( index ) : _remaining[_indexes[index]];
        set
        {
            if ( _indexes[index] < 0 )
                _set( index, value );
            else
                _remaining[_indexes[index]] = value;
        }
    }

    /// <summary>
    /// Whether any of the expressions holds a node.
    /// </summary>
    internal static bool Any( IReadOnlyList<Expression> expressions )
    {
        var finder = new Finder();

        for ( var index = 0; index < expressions.Count && !finder.Found; index++ )
            finder.Visit( expressions[index] );

        return finder.Found;
    }

    /// <summary>
    /// Replaces a node whose variables have moved.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="move">Gives the field that holds a variable, or the variable when it has not moved.</param>
    internal static Expression Replace( RuntimeVariablesExpression node, Func<ParameterExpression, Expression> move )
    {
        var variables = node.Variables;

        var remaining = new List<ParameterExpression>( variables.Count );
        var getters = new List<SwitchCase>( variables.Count );
        var setters = new List<SwitchCase>( variables.Count );
        var indexes = new int[variables.Count];

        var value = Parameter( typeof( object ), "value" );

        for ( var i = 0; i < variables.Count; i++ )
        {
            var target = move( variables[i] );

            if ( target is ParameterExpression variable )
            {
                indexes[i] = remaining.Count;
                remaining.Add( variable );
                continue;
            }

            indexes[i] = -1;
            getters.Add( SwitchCase( Convert( target, typeof( object ) ), Constant( i ) ) );
            setters.Add( SwitchCase( Block( Assign( target, Convert( value, target.Type ) ), Empty() ), Constant( i ) ) );
        }

        if ( getters.Count == 0 )
            return RuntimeVariables( remaining );

        var index = Parameter( typeof( int ), "index" );

        return Convert(
            New( typeof( HoistedRuntimeVariables ).GetConstructors()[0],
                remaining.Count == 0 ? Constant( null, typeof( IRuntimeVariables ) ) : RuntimeVariables( remaining ),
                Constant( indexes ),
                Lambda<Func<int, object>>( Switch( index, Constant( null, typeof( object ) ), [.. getters] ), index ),
                Lambda<Action<int, object>>( Switch( index, Empty(), [.. setters] ), index, value ) ),
            node.Type );
    }

    private sealed class Finder : ExpressionVisitor
    {
        public bool Found { get; private set; }

        public override Expression Visit( Expression node ) => Found ? node : base.Visit( node );

        protected override Expression VisitRuntimeVariables( RuntimeVariablesExpression node )
        {
            Found = true;
            return node;
        }
    }
}
