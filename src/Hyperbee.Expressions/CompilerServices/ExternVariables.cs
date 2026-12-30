using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Reflection.Emit;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// Carries the variables a coroutine body reads from its enclosing scope through fields on
/// the state machine, so the body itself stays closed.
/// </summary>
/// <remarks>
/// A closed body can be compiled once and embedded as a constant delegate. An open one has
/// to be materialized per call by the enclosing compiler's closure machinery, which costs
/// an order of magnitude more per state machine.
///
/// Copying a variable into a field shares it only when the body never assigns the variable
/// itself. That holds for a variable already hoisted into a cell -- the body assigns
/// <c>cell.Value</c>, never the cell -- which is the form <see cref="CoroutineClosureRewriter"/>
/// produces. A body that assigns a variable directly is left open, and the enclosing
/// compiler shares it as before.
/// </remarks>
internal sealed class ExternVariables
{
    private const string FieldPrefix = "__extern<";

    private readonly ParameterExpression[] _variables;
    private readonly string[] _fieldNames;
    private FieldBuilder[] _fields;

    private ExternVariables( ParameterExpression[] variables, string[] fieldNames )
    {
        _variables = variables;
        _fieldNames = fieldNames;
    }

    public int Count => _variables.Length;

    /// <summary>
    /// Selects the free variables that can be carried by field. Returns null when there are
    /// none, or when any of them is assigned by the body and so has to stay shared. In that case
    /// <paramref name="isShared"/> is true, and the body needs a closure.
    /// </summary>
    public static ExternVariables Create(
        IReadOnlyList<ParameterExpression> declared,
        IReadOnlyList<Expression> expressions,
        out bool isShared )
    {
        var free = FreeVariableScanner.Find( declared, expressions, out var assigned );

        // A loop declares its variable only once it is reduced, so the scan can report one
        // that is not really free. Without a closure to fall back on, carry the cells and let
        // the builder check the finished body.

        if ( CoroutineBuilderContext.Current is ICoroutineModuleProvider )
            free.RemoveWhere( variable => assigned.Contains( variable ) || !CanCarry( variable ) );

        isShared = free.Count > 0;

        if ( free.Count == 0 || ( assigned.Count > 0 && free.Overlaps( assigned ) ) )
            return null;

        // Copying a variable into a field is a snapshot unless the variable is itself a
        // shared cell -- the enclosing scope can write it while the machine is suspended.
        // Only cells qualify, which is what CoroutineClosureRewriter produces.

        foreach ( var variable in free )
        {
            if ( !CanCarry( variable ) )
                return null;
        }

        isShared = false;

        var variables = new ParameterExpression[free.Count];
        var fieldNames = new string[free.Count];

        var index = 0;

        foreach ( var variable in free )
        {
            variables[index] = variable;
            fieldNames[index] = $"{FieldPrefix}{index}>";
            index++;
        }

        return new ExternVariables( variables, fieldNames );
    }

    // A block inside another block reads the outer one's variables through its state machine,
    // which is one object for as long as it runs. A state machine has an open type only while
    // its body is emitted into it.

    private static bool CanCarry( ParameterExpression variable ) =>
        variable.Type.IsGenericType && variable.Type.GetGenericTypeDefinition() == typeof( StrongBox<> )
        || variable.Type is TypeBuilder && CoroutineBuilderContext.Current is ICoroutineModuleProvider;

    public IEnumerable<Type> FieldTypes => _variables.Select( FieldType );

    public void DefineFields( TypeBuilder typeBuilder )
    {
        _fields = new FieldBuilder[_variables.Length];

        for ( var index = 0; index < _variables.Length; index++ )
        {
            _fields[index] = typeBuilder.DefineField( _fieldNames[index], FieldType( _variables[index] ), FieldAttributes.Public );
        }
    }

    // The type of an enclosing state machine is still open, so a field can't have it yet

    private static Type FieldType( ParameterExpression variable ) =>
        variable.Type is TypeBuilder ? typeof( object ) : variable.Type;

    /// <summary>
    /// Adds the fields carrying the enclosing variables, so a copy of the machine can carry
    /// them too.
    /// </summary>
    public void AddFields( List<FieldBuilder> fields )
    {
        fields.AddRange( _fields );
    }

    /// <summary>
    /// Assignments that copy each variable into its state-machine field. Emitted in the
    /// enclosing expression, where the variables are in scope.
    /// </summary>
    public IEnumerable<Expression> AssignFields( Expression stateMachine, Type stateMachineType )
    {
        for ( var index = 0; index < _variables.Length; index++ )
        {
            yield return Assign(
                Field( stateMachine, stateMachineType.GetField( _fieldNames[index] )! ),
                _variables[index]
            );
        }
    }

    /// <summary>
    /// Adds each variable to <paramref name="members"/> as a read of its state-machine
    /// field, so the hoisting pass substitutes them along with the hoisted locals.
    /// </summary>
    /// <remarks>
    /// This used to be a separate pass over the finished body. It is the same substitution
    /// the hoisting visitor already performs, and every reference to an extern variable is
    /// in the lowered user code that visitor covers -- what surrounds it is built here from
    /// the state field, the success flag and the exit label, none of which are extern.
    /// </remarks>
    public void AddFieldMembers(
        Dictionary<ParameterExpression, Expression> members,
        ParameterExpression stateMachine,
        Type stateMachineType )
    {
        for ( var index = 0; index < _variables.Length; index++ )
        {
            // A body emitted into a type that is still open resolves through the builders;
            // one built after CreateType() resolves by name on the finished type.
            var field = stateMachineType is TypeBuilder
                ? _fields[index]
                : (FieldInfo) stateMachineType.GetField( _fieldNames[index] )!;

            var member = Field( stateMachine, field );

            members[_variables[index]] = member.Type == _variables[index].Type
                ? member
                : Convert( member, _variables[index].Type );
        }
    }
}
