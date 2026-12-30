using System.Linq.Expressions;
using System.Reflection;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// Reports whether an expression references anything that is not publicly visible, or a library that
/// a shared module can't refer to.
/// </summary>
/// <remarks>
/// An expression tree may name members that source could not: a <c>DynamicMethod</c> is
/// created with visibility checks skipped, so a private method or a constant of a private
/// type compiles and runs. A body emitted into a <c>MethodBuilder</c> gets no such
/// exemption, so a coroutine whose body reaches a non-public member keeps the delegate form.
/// Emitting into the type is an optimization; it must never narrow what compiles.
/// </remarks>
internal sealed class VisibilityScanner : DeepVisitor
{
    private bool _found;

    // The last types that passed, because a type is often followed by itself

    private Type _usable;
    private Type _usableBefore;

    public static bool HasNonPublicReferences( IReadOnlyList<Expression> expressions )
    {
        var scanner = new VisibilityScanner();

        for ( var index = 0; index < expressions.Count && !scanner._found; index++ )
        {
            scanner.Visit( expressions[index] );
        }

        return scanner._found;
    }

    public override Expression Visit( Expression node )
    {
        if ( _found || node == null )
            return node;

        if ( node != null && !CanUse( node.Type ) )
        {
            _found = true;
            return node;
        }

        return base.Visit( node );
    }

    protected override Expression VisitMethodCall( MethodCallExpression node )
    {
        Check( node.Method );
        CheckArguments( node.Method, node );
        return base.VisitMethodCall( node );
    }

    protected override Expression VisitMember( MemberExpression node )
    {
        Check( node.Member );
        return base.VisitMember( node );
    }

    protected override Expression VisitNew( NewExpression node )
    {
        if ( node.Constructor != null )
        {
            Check( node.Constructor );
            CheckArguments( node.Constructor, node );
        }

        return base.VisitNew( node );
    }

    protected override Expression VisitIndex( IndexExpression node )
    {
        if ( node.Indexer != null )
            Check( node.Indexer );

        return base.VisitIndex( node );
    }

    protected override Expression VisitInvocation( InvocationExpression node )
    {
        if ( typeof( Delegate ).IsAssignableFrom( node.Expression.Type ) )
            CheckArguments( node.Expression.Type.GetMethod( "Invoke" ), node );

        return base.VisitInvocation( node );
    }

    protected override Expression VisitBinary( BinaryExpression node )
    {
        if ( IsAssignment( node.NodeType ) && HasNonPublicSetter( node.Left ) )
            _found = true;

        if ( node.Method != null )
            Check( node.Method );

        return base.VisitBinary( node );
    }

    protected override Expression VisitUnary( UnaryExpression node )
    {
        if ( IsAssignment( node.NodeType ) && HasNonPublicSetter( node.Operand ) )
            _found = true;

        if ( node.Method != null )
            Check( node.Method );

        return base.VisitUnary( node );
    }

    protected override Expression VisitTypeBinary( TypeBinaryExpression node )
    {
        Check( node.TypeOperand );
        return base.VisitTypeBinary( node );
    }

    protected override Expression VisitSwitch( SwitchExpression node )
    {
        if ( node.Comparison != null )
            Check( node.Comparison );

        return base.VisitSwitch( node );
    }

    protected override CatchBlock VisitCatchBlock( CatchBlock node )
    {
        Check( node.Test );
        return base.VisitCatchBlock( node );
    }

    protected override ElementInit VisitElementInit( ElementInit node )
    {
        Check( node.AddMethod );
        return base.VisitElementInit( node );
    }

    protected override MemberBinding VisitMemberBinding( MemberBinding node )
    {
        // An assignment calls the setter of a property, and the others change what its getter returns

        if ( node is MemberAssignment && node.Member is PropertyInfo { SetMethod: { } setter } )
            Check( setter );
        else
            Check( node.Member );

        return base.VisitMemberBinding( node );
    }

    // What an extension uses, such as a constant, can show only in its reduced form

    protected override Expression VisitExtension( Expression node )
    {
        if ( !ExtensionReducer.CanReduce( node ) )
            return base.VisitExtension( node );

        Visit( node.Reduce() );
        return node;
    }

    // A property that is passed by reference is assigned after the call. Reading the arguments from
    // the node makes no list of them.

    private void CheckArguments( MethodBase method, IArgumentProvider arguments )
    {
        for ( var index = 0; index < arguments.ArgumentCount && !_found; index++ )
        {
            if ( HasNonPublicSetter( arguments.GetArgument( index ) ) )
                _found = method.GetParameters()[index].ParameterType.IsByRef;
        }
    }

    // From AddAssign to PostDecrementAssign, each one is an assignment

    private static bool IsAssignment( ExpressionType nodeType ) => nodeType
        is ExpressionType.Assign
        or (>= ExpressionType.AddAssign and <= ExpressionType.PostDecrementAssign);

    private static bool HasNonPublicSetter( Expression node ) => node switch
    {
        MemberExpression { Member: PropertyInfo property } => property.SetMethod is { IsPublic: false },
        IndexExpression { Indexer: { } indexer } => indexer.SetMethod is { IsPublic: false },
        _ => false
    };

    private void Check( Type type )
    {
        if ( !CanUse( type ) )
            _found = true;
    }

    private void Check( MemberInfo member )
    {
        if ( _found )
            return;

        _found = member switch
        {
            MethodInfo method => !method.IsPublic || !CanUse( method.DeclaringType )
                || HasNonPublicGenericArgument( method ),
            ConstructorInfo constructor => !constructor.IsPublic || !CanUse( constructor.DeclaringType ),
            FieldInfo field => !field.IsPublic || !CanUse( field.DeclaringType ),
            PropertyInfo property => property.GetMethod is { IsPublic: false } || !CanUse( property.DeclaringType ),
            _ => !CanUse( member.DeclaringType )
        };
    }

    private bool HasNonPublicGenericArgument( MethodInfo method )
    {
        // Asking a non-generic method for its arguments is the common case, and it answers
        // without allocating.

        if ( !method.IsGenericMethod )
            return false;

        var arguments = method.GetGenericArguments();

        for ( var index = 0; index < arguments.Length; index++ )
        {
            if ( !CanUse( arguments[index] ) )
                return true;
        }

        return false;
    }

    // A body in a machine's module finds a library by name, and one in another load context can have
    // the name of one that the module already uses

    private bool CanUse( Type type )
    {
        if ( type == null || ReferenceEquals( type, _usable ) || ReferenceEquals( type, _usableBefore ) )
            return true;

        if ( !IsVisible( type ) || LibraryScope.IsNeededFor( type ) )
            return false;

        _usableBefore = _usable;
        _usable = type;

        return true;
    }

    internal static bool IsVisible( Type type )
    {
        if ( type == null )
            return true;

        if ( type.IsByRef || type.IsPointer || type.IsArray )
            return IsVisible( type.GetElementType() );

        if ( type.IsGenericParameter )
            return true;

        for ( var declaring = type; declaring != null; declaring = declaring.DeclaringType )
        {
            if ( !( declaring.IsPublic || declaring.IsNestedPublic ) )
                return false;
        }

        if ( !type.IsGenericType )
            return true;

        foreach ( var argument in type.GetGenericArguments() )
        {
            if ( !IsVisible( argument ) )
                return false;
        }

        return true;
    }
}
