using System.Collections;
using System.Linq.Expressions;
using Hyperbee.Expressions.CompilerServices;
using System.Reflection;
using Hyperbee.Expressions.Internal;

namespace Hyperbee.Expressions;

public class ForEachExpression : Expression
{
    private static readonly MethodInfo GetCurrentMethod;
    private static readonly MethodInfo MoveNextMethod;
    private static readonly MethodInfo GetEnumeratorMethod;
    private static readonly MethodInfo DisposeMethod;
    private static readonly MethodInfo GetArrayEnumeratorMethod;

    private Expression _reduced;

    public Expression Collection { get; }
    public ParameterExpression Element { get; }
    public Expression Body { get; }

    public LabelTarget BreakLabel { get; } = Label( "break" );
    public LabelTarget ContinueLabel { get; } = Label( "continue" );

    static ForEachExpression()
    {
        GetEnumeratorMethod = typeof( IEnumerable ).GetMethod( "GetEnumerator" );
        MoveNextMethod = typeof( IEnumerator ).GetMethod( "MoveNext" );
        GetCurrentMethod = typeof( IEnumerator ).GetProperty( "Current" )!.GetMethod;
        DisposeMethod = typeof( IDisposable ).GetMethod( "Dispose" );
        GetArrayEnumeratorMethod = typeof( ArrayItems ).GetMethod( nameof( ArrayItems.GetEnumerator ) );
    }

    internal ForEachExpression( Expression collection, ParameterExpression element, Expression body )
    {
        ThrowIfInvalid( collection, element, body );

        Collection = collection;
        Element = element;
        Body = body;
    }

    internal ForEachExpression( Expression collection, ParameterExpression element, LoopBody body )
    {
        ThrowIfInvalid( collection, element, body );

        Collection = collection;
        Element = element;
        Body = body( BreakLabel, ContinueLabel );
    }

    internal ForEachExpression( Expression collection, ParameterExpression element, Expression body, LabelTarget breakLabel, LabelTarget continueLabel )
    {
        ThrowIfInvalid( collection, element, body );

        ThrowIf.Null( breakLabel, nameof( breakLabel ) );
        ThrowIf.Null( continueLabel, nameof( continueLabel ) );

        Collection = collection;
        Element = element;
        Body = body;
        BreakLabel = breakLabel;
        ContinueLabel = continueLabel;
    }

    private static void ThrowIfInvalid( Expression collection, ParameterExpression element, object body )
    {
        ThrowIf.Null( collection, nameof( collection ) );
        ThrowIf.Null( element, nameof( element ) );
        ThrowIf.Null( body, nameof( body ) );

        if ( !typeof( IEnumerable ).IsAssignableFrom( collection.Type ) )
            throw new ArgumentException( $"Collection must implement {nameof( IEnumerable )}.", nameof( collection ) );
    }

    public override Type Type => typeof( void );
    public override ExpressionType NodeType => ExpressionType.Extension;

    public override bool CanReduce => true;

    // Kept, because a block is scanned several times, and each scan reduces the loop again

    public override Expression Reduce() => _reduced ??= CreateLoop();

    private BlockExpression CreateLoop()
    {
        var enumerator = Variable( typeof( IEnumerator ), "enumerator" );
        var itemType = FindItemType( Collection.Type, Element.Type );

        // The element is declared inside the loop, so that each pass has a variable of its own,
        // as in C#. A lambda made in one pass keeps the element of that pass.

        var loop = Loop(
            IfThenElse(
                Call( enumerator, MoveNextMethod! ),
                Block(
                    [Element],
                    Assign( Element, ConvertItem( Call( enumerator, GetCurrentMethod! ), itemType, Element.Type ) ),
                    Body
                ),
                Break( BreakLabel )
            ),
            BreakLabel,
            ContinueLabel
        );

        // IEnumerator is not disposable itself, but the enumerator behind it can be.
        // Disposing it is what runs the cleanup code of an iterator left early.
        //
        // A type test would be shorter, but the interpreter needs the stack that comparing takes. With less,
        // it skips a filtered catch in the body.

        var disposable = TypeAs( enumerator, typeof( IDisposable ) );
        var dispose = IfThen(
            NotEqual( disposable, Constant( null, typeof( IDisposable ) ) ),
            Call( disposable, DisposeMethod! )
        );

        return Block(
            [enumerator],
            Assign( enumerator, CallGetEnumerator( Collection, itemType ) ), // Initialize the enumerator
            TryFinally( loop, dispose )
        );
    }

    // .NET lets an int[] be cast to a uint[], or to an IEnumerable<uint>, and the same for other integers
    // and enums of one size. The items of its IEnumerator still box as int, which doesn't unbox to a uint.
    // Those of its IEnumerator<uint> box as uint.

    private static MethodCallExpression CallGetEnumerator( Expression collection, Type itemType )
    {
        var type = collection.Type;

        if ( itemType == null || !(type.IsArray || type.IsInterface) || !IsInteger( itemType ) )
            return Call( collection, GetEnumeratorMethod );

        // An array of more dimensions has no IEnumerator<uint>

        return type.IsArray && !type.IsSZArray
            ? Call( GetArrayEnumeratorMethod.MakeGenericMethod( itemType ), collection )
            : Call( collection, typeof( IEnumerable<> ).MakeGenericType( itemType ).GetMethod( nameof( IEnumerable.GetEnumerator ) )! );
    }

    private static bool IsInteger( Type type ) =>
        Type.GetTypeCode( type ) is >= TypeCode.SByte and <= TypeCode.UInt64 || type == typeof( nint ) || type == typeof( nuint );

    // The type that the collection says its items have, or null when it says none or more than one

    private static Type FindItemType( Type collectionType, Type elementType )
    {
        // Most often it is the element type, which is quick to ask. An array has to be asked itself,
        // because .NET says that a uint[] is an IEnumerable<int>.

        if ( collectionType.IsArray )
            return collectionType.GetElementType();

        if ( !elementType.IsByRefLike && typeof( IEnumerable<> ).MakeGenericType( elementType ).IsAssignableFrom( collectionType ) )
            return elementType;

        var itemTypes = collectionType.GetInterfaces()
            .Append( collectionType )
            .Where( type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof( IEnumerable<> ) )
            .Select( type => type.GetGenericArguments()[0] )
            .ToArray();

        return itemTypes.Length == 1 ? itemTypes[0] : null;
    }

    // An item arrives as an object, and unboxing it does not convert it. So one of another type
    // than the element is unboxed as the type that the collection has, and then converted, as C# does.

    private static UnaryExpression ConvertItem( Expression item, Type itemType, Type elementType )
    {
        if ( itemType == null || elementType.IsAssignableFrom( itemType ) )
            return Convert( item, elementType );

        try
        {
            return Convert( Convert( item, itemType ), elementType );
        }
        catch ( InvalidOperationException ) // no conversion is defined, but an item can still be of the type
        {
            return Convert( item, elementType );
        }
    }

    protected override Expression VisitChildren( ExpressionVisitor visitor )
    {
        var newCollection = visitor.Visit( Collection );
        var (variables, children) = DeclaredScope.Visit( visitor, [Element], Body );

        return newCollection == Collection && variables[0] == Element && children[0] == Body
            ? this
            : new ForEachExpression( newCollection, variables[0], children[0], BreakLabel, ContinueLabel );
    }
}

public static partial class ExpressionExtensions
{
    public static ForEachExpression ForEach( Expression collection, ParameterExpression element, Expression body )
    {
        return new ForEachExpression( collection, element, body );
    }

    public static ForEachExpression ForEach( Expression collection, ParameterExpression element, Expression body, LabelTarget breakLabel, LabelTarget continueLabel )
    {
        return new ForEachExpression( collection, element, body, breakLabel, continueLabel );
    }

    public static ForEachExpression ForEach( Expression collection, ParameterExpression element, LoopBody body )
    {
        return new ForEachExpression( collection, element, body );
    }
}
