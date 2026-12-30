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

        // The element is declared inside the loop, so that each pass has a variable of its own,
        // as in C#. A lambda made in one pass keeps the element of that pass.

        var loop = Loop(
            IfThenElse(
                Call( enumerator, MoveNextMethod! ),
                Block(
                    [Element],
                    Assign( Element, ConvertItem( Call( enumerator, GetCurrentMethod! ) ) ),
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
            Assign( enumerator, Call( Collection, GetEnumeratorMethod ) ), // Initialize the enumerator
            TryFinally( loop, dispose )
        );
    }

    // An item arrives as an object, and unboxing it does not convert it. So one of another type
    // than the element is unboxed as the type that the collection has, and then converted, as C# does.

    private UnaryExpression ConvertItem( Expression item )
    {
        var elementType = Element.Type;

        // Most often the collection has items of the element type, which is quick to ask. An array needs
        // the long way, because .NET says that a uint[] is an IEnumerable<int>.

        if ( !Collection.Type.IsArray && !elementType.IsByRefLike
            && typeof( IEnumerable<> ).MakeGenericType( elementType ).IsAssignableFrom( Collection.Type ) )
            return Convert( item, elementType );

        var itemTypes = Collection.Type.GetInterfaces()
            .Append( Collection.Type )
            .Where( type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof( IEnumerable<> ) )
            .Select( type => type.GetGenericArguments()[0] )
            .ToArray();

        if ( itemTypes.Length != 1 || elementType.IsAssignableFrom( itemTypes[0] ) )
            return Convert( item, elementType );

        try
        {
            return Convert( Convert( item, itemTypes[0] ), elementType );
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
