using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using Hyperbee.Collections;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices;

// Support for hoisting lowered local variables onto state-machine fields.
//
// Distinct ParameterExpression instances may share the same name, and a name may be
// null. Names can never identify a variable, so field names are uniquified and variables
// are tracked by instance.

internal static class HoistedVariables
{
    // The types of the fields that DefineFields defines

    public static IEnumerable<Type> FieldTypes( LinkedDictionary<ParameterExpression, ParameterExpression> scopedVariables )
    {
        foreach ( var (_, variable) in scopedVariables.EnumerateItems( LinkedNode.Current ) )
        {
            if ( !variable.Type.IsByRefLike )
                yield return variable.Type;
        }
    }

    // Define one field per hoisted variable, returning the generated field names.

    public static Dictionary<ParameterExpression, FieldBuilder> DefineFields(
        TypeBuilder typeBuilder,
        LinkedDictionary<ParameterExpression, ParameterExpression> scopedVariables,
        params string[] reservedNames )
    {
        var fields = new Dictionary<ParameterExpression, FieldBuilder>();
        var usedNames = new HashSet<string>( reservedNames, StringComparer.Ordinal );

        foreach ( var (_, variable) in scopedVariables.EnumerateItems( LinkedNode.Current ) )
        {
            // No field can hold a span, so it is a local. See SpanFlow.

            if ( variable.Type.IsByRefLike || fields.ContainsKey( variable ) )
                continue;

            var fieldName = UniqueName( variable, usedNames );

            fields[variable] = typeBuilder.DefineField( fieldName, variable.Type, FieldAttributes.Public );
        }

        return fields;

        static string UniqueName( ParameterExpression variable, HashSet<string> usedNames )
        {
            var baseName = string.IsNullOrEmpty( variable.Name ) ? "__var<>" : variable.Name;

            if ( usedNames.Add( baseName ) )
                return baseName;

            for ( var index = 1; ; index++ )
            {
                var name = $"{baseName}#{index}";

                if ( usedNames.Add( name ) )
                    return name;
            }
        }
    }

    // Bind the generated field names to the fields of the created type.

    public static Dictionary<ParameterExpression, FieldInfo> MapFields(
        Dictionary<ParameterExpression, FieldBuilder> defined,
        FieldInfo[] fields )
    {
        var fieldsByName = new Dictionary<string, FieldInfo>( fields.Length, StringComparer.Ordinal );

        for ( var index = 0; index < fields.Length; index++ )
        {
            fieldsByName[fields[index].Name] = fields[index];
        }
        var variableFields = new Dictionary<ParameterExpression, FieldInfo>( defined.Count );

        foreach ( var (variable, field) in defined )
        {
            variableFields[variable] = fieldsByName[field.Name];
        }

        return variableFields;
    }

    /// <summary>
    /// The defined fields as-is, for a body emitted into the type while it is still open.
    /// </summary>
    public static Dictionary<ParameterExpression, FieldInfo> AsFields(
        Dictionary<ParameterExpression, FieldBuilder> defined )
    {
        var variableFields = new Dictionary<ParameterExpression, FieldInfo>( defined.Count );

        foreach ( var (variable, field) in defined )
        {
            variableFields[variable] = field;
        }

        return variableFields;
    }
}

// Rewrites hoisted variable references to state-machine field accesses.
//
// A variable is matched by instance, never by name. Declaration sites that re-declare a
// hoisted variable (blocks, catch blocks, lambdas, and nested coroutine blocks) introduce
// a new scope, so the variable is shadowed for the duration of that subtree.

internal sealed class HoistingVisitor : DeepVisitor
{
    private readonly Dictionary<ParameterExpression, Expression> _fieldMembers;
    // A variable shadowed more than once is unshadowed in the same order, so the depth is a
    // count rather than a flag. A list scanned per parameter node was the alternative.
    private readonly Dictionary<ParameterExpression, int> _shadowDepth = [];
    private readonly List<ParameterExpression> _shadowed = [];

    public HoistingVisitor(
        ParameterExpression stateMachine,
        IReadOnlyDictionary<ParameterExpression, FieldInfo> variableFields,
        ExternVariables externVariables = null )
    {
        _fieldMembers = new Dictionary<ParameterExpression, Expression>(
            variableFields.Count + ( externVariables?.Count ?? 0 ) );

        foreach ( var (variable, field) in variableFields )
        {
            _fieldMembers[variable] = Field( stateMachine, field );
        }

        // Variables read from the enclosing scope substitute the same way, so they ride
        // along here rather than in a second pass over the finished body.

        externVariables?.AddFieldMembers( _fieldMembers, stateMachine, stateMachine.Type );
    }

    protected override Expression VisitParameter( ParameterExpression node )
    {
        if ( _shadowDepth.ContainsKey( node ) )
            return node;

        return _fieldMembers.TryGetValue( node, out var fieldAccess )
            ? fieldAccess
            : node;
    }

    protected override Expression VisitBinary( BinaryExpression node )
    {
        // The interpreter writes to a copy when it assigns a member of a struct that is in a
        // field, so change a local copy and store that.

        return IsStructMemberAssignment( node, out var member ) && Visit( member.Expression ) is MemberExpression field
            ? AssignStructMember( node.Type, member, field, Visit( node.Right ) )
            : base.VisitBinary( node );
    }

    internal static bool IsStructMemberAssignment( BinaryExpression node, out MemberExpression member )
    {
        member = node.Left as MemberExpression;

        return node.NodeType == ExpressionType.Assign
            && member is { Expression: ParameterExpression { Type.IsValueType: true } };
    }

    internal static Expression AssignStructMember( Type type, MemberExpression member, Expression field, Expression right )
    {
        var value = Variable( type, "value" );
        var copy = Variable( field.Type, "copy" );

        return Block(
            [value, copy],
            Assign( value, right ),
            Assign( copy, field ),
            Assign( member.Update( copy ), value ),
            Assign( field, copy ),
            value );
    }

    protected override Expression VisitRuntimeVariables( RuntimeVariablesExpression node )
    {
        return HoistedRuntimeVariables.Replace( node, VisitParameter );
    }

    protected override Expression VisitBlock( BlockExpression node )
    {
        var count = Shadow( node.Variables );

        try
        {
            return base.VisitBlock( node );
        }
        finally
        {
            Unshadow( count );
        }
    }

    protected override CatchBlock VisitCatchBlock( CatchBlock node )
    {
        var count = node.Variable != null ? Shadow( [node.Variable] ) : 0;

        try
        {
            return base.VisitCatchBlock( node );
        }
        finally
        {
            Unshadow( count );
        }
    }

    protected override Expression VisitLambda<T>( Expression<T> node )
    {
        var count = Shadow( node.Parameters );

        try
        {
            return base.VisitLambda( node );
        }
        finally
        {
            Unshadow( count );
        }
    }

    protected override Expression VisitExtension( Expression node )
    {
        var variables = node switch
        {
            AsyncBlockExpression asyncBlock => asyncBlock.Variables,
            EnumerableBlockExpression enumerableBlock => enumerableBlock.Variables,
            _ => null
        };

        if ( variables == null )
            return ExtensionReducer.CanReduce( node ) ? Visit( node.Reduce() ) : base.VisitExtension( node );

        var count = Shadow( variables );

        try
        {
            return base.VisitExtension( node );
        }
        finally
        {
            Unshadow( count );
        }
    }

    private int Shadow( IReadOnlyList<ParameterExpression> variables )
    {
        var count = 0;

        for ( var index = 0; index < variables.Count; index++ )
        {
            var variable = variables[index];

            if ( !_fieldMembers.ContainsKey( variable ) )
                continue;

            _shadowed.Add( variable );
            _shadowDepth[variable] = _shadowDepth.TryGetValue( variable, out var depth ) ? depth + 1 : 1;
            count++;
        }

        return count;
    }

    private void Unshadow( int count )
    {
        if ( count > 0 )
            for ( var index = _shadowed.Count - count; index < _shadowed.Count; index++ )
            {
                var variable = _shadowed[index];

                if ( _shadowDepth[variable] == 1 )
                    _shadowDepth.Remove( variable );
                else
                    _shadowDepth[variable] -= 1;
            }

            _shadowed.RemoveRange( _shadowed.Count - count, count );
    }
}
