using System.Linq.Expressions;
using System.Reflection;
using Hyperbee.Expressions.Visitors;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.CompilerServices.Lowering;

/// <summary>
/// Keeps the order in which a coroutine block evaluates the operands of an expression.
/// </summary>
/// <remarks>
/// <para>
/// Lowering moves an await out of the expression that it is in. What is left of the expression
/// runs after it, so <c>f() + await x</c> would call <c>f</c> late, and <c>a &amp;&amp; await x</c>
/// would wait whatever <c>a</c> is. Two rewrites, made before lowering, take care of both.
/// </para>
/// <para>
/// The operands before the last one that suspends are saved in variables:
/// </para>
/// <code>
/// t = f(); t + await x
/// </code>
/// <para>
/// An operator that can skip its right side becomes a condition when that side suspends:
/// </para>
/// <code>
/// a ? await x : false
/// </code>
/// </remarks>
internal sealed class OperandRewriter : DeepVisitor
{
    private readonly SuspensionMatcher _matcher;
    private readonly Expression[] _expressions;

    // The variables that the block and the blocks around the visitor declare, and those that something
    // like a lambda keeps

    private readonly HashSet<ParameterExpression> _declared;
    private HashSet<ParameterExpression> _kept;

    private OperandRewriter( ParameterExpression[] variables, Expression[] expressions, ExpressionMatcher lowered )
    {
        _matcher = new SuspensionMatcher( lowered );
        _expressions = expressions;
        _declared = [.. variables];
    }

    /// <summary>
    /// Rewrites the expressions of a block.
    /// </summary>
    /// <param name="variables">The variables that the block declares.</param>
    /// <param name="expressions">The block's expressions, with every extension that is lowered reduced.</param>
    /// <param name="lowered">Matches the expressions that cause what contains them to be lowered.</param>
    public static Expression[] Rewrite( ParameterExpression[] variables, Expression[] expressions, ExpressionMatcher lowered )
    {
        var rewriter = new OperandRewriter( variables, expressions, lowered );
        return Array.ConvertAll( expressions, rewriter.Visit );
    }

    public override Expression Visit( Expression node )
    {
        // Everything else is left alone. An extension may not survive being rebuilt.

        return node == null || !_matcher.HasMatch( node ) ? node : base.Visit( node );
    }

    protected override Expression VisitLambda<T>( Expression<T> node ) => node;

    protected override Expression VisitBlock( BlockExpression node )
    {
        _declared.UnionWith( node.Variables );
        return base.VisitBlock( node );
    }

    protected override CatchBlock VisitCatchBlock( CatchBlock node )
    {
        if ( node.Variable != null )
            _declared.Add( node.Variable );

        return base.VisitCatchBlock( node );
    }

    protected override Expression VisitBinary( BinaryExpression node )
    {
        if ( _matcher.HasMatch( node.Right ) )
        {
            switch ( node.NodeType )
            {
                case ExpressionType.AndAlso or ExpressionType.OrElse:
                    return AndOr( node, Visit( node.Left ), Visit( node.Right ) );

                case ExpressionType.Coalesce:
                    return Coalesce( node, Visit( node.Left ), Visit( node.Right ) );
            }

            // x += y becomes x = x + y, which reads x before it evaluates y

            if ( node.CanReduce )
                return Visit( node.Reduce() );
        }

        // Nothing comes before the value, so there is nothing to save

        if ( node is { NodeType: ExpressionType.Assign, Left: ParameterExpression } )
            return node.Update( node.Left, node.Conversion, Visit( node.Right ) );

        var left = node.NodeType == ExpressionType.Assign || node.CanReduce ? Place( node.Left ) : Value( node.Left );

        return Save( node, [left, Value( node.Right )], parts => node.Update( parts[0], node.Conversion, parts[1] ) );
    }

    protected override Expression VisitUnary( UnaryExpression node )
    {
        // x++ on a[await i] writes to the element, so it is an assignment too

        return node.CanReduce ? Visit( node.Reduce() ) : base.VisitUnary( node );
    }

    protected override Expression VisitMember( MemberExpression node ) => Save( node, [Place( node )], parts => parts[0] );

    protected override Expression VisitIndex( IndexExpression node ) => Save( node, [Place( node )], parts => parts[0] );

    protected override Expression VisitMethodCall( MethodCallExpression node ) => Save( node, [Call( node )], parts => parts[0] );

    protected override Expression VisitNew( NewExpression node ) => Save( node, [New( node )], parts => parts[0] );

    protected override Expression VisitInvocation( InvocationExpression node )
    {
        var signature = node.Expression is LambdaExpression lambda ? lambda.Type : node.Expression.Type;
        var parameters = signature.GetMethod( "Invoke" )?.GetParameters();

        return Save( node, [Value( node.Expression ), .. Arguments( node.Arguments, parameters )], parts => node.Update( parts[0], parts.Skip( 1 ) ) );
    }

    protected override Expression VisitNewArray( NewArrayExpression node )
    {
        return Save( node, [.. node.Expressions.Select( Value )], node.Update );
    }

    protected override Expression VisitDynamic( DynamicExpression node )
    {
        return Save( node, [.. node.Arguments.Select( Value )], node.Update );
    }

    // new T { A = x } becomes t = new T(); t.A = x; t

    protected override Expression VisitMemberInit( MemberInitExpression node )
    {
        var created = Variable( node.Type, "created" );
        var body = new List<Expression> { Assign( created, node.NewExpression ) };

        var variables = new List<ParameterExpression> { created };

        AddBindings( variables, body, created, node.Bindings );
        body.Add( created );

        return Visit( Block( node.Type, variables, body ) );
    }

    protected override Expression VisitListInit( ListInitExpression node )
    {
        var created = Variable( node.Type, "created" );
        var body = new List<Expression> { Assign( created, node.NewExpression ) };

        body.AddRange( node.Initializers.Select( item => Expression.Call( created, item.AddMethod, item.Arguments ) ) );
        body.Add( created );

        return Visit( Block( node.Type, [created], body ) );
    }

    private static void AddBindings( List<ParameterExpression> variables, List<Expression> body, Expression target, IEnumerable<MemberBinding> bindings )
    {
        foreach ( var binding in bindings )
        {
            var member = MakeMemberAccess( target, binding.Member );

            switch ( binding )
            {
                case MemberAssignment assignment:
                    body.Add( Assign( member, assignment.Expression ) );
                    break;

                case MemberListBinding list:
                    body.AddRange( list.Initializers.Select( item => Expression.Call( member, item.AddMethod, item.Arguments ) ) );
                    break;

                case MemberMemberBinding members when member.Type.IsValueType:

                    // Not every compiler can write to a struct inside another object, so change
                    // a copy and store that

                    var copy = Variable( member.Type, "member" );

                    variables.Add( copy );
                    body.Add( Assign( copy, member ) );
                    AddBindings( variables, body, copy, members.Bindings );
                    body.Add( Assign( member, copy ) );
                    break;

                case MemberMemberBinding members:
                    AddBindings( variables, body, member, members.Bindings );
                    break;
            }
        }
    }

    protected override Expression VisitSwitch( SwitchExpression node )
    {
        if ( !node.Cases.Any( item => item.TestValues.Any( _matcher.HasMatch ) ) )
            return base.VisitSwitch( node );

        // A switch compares with one test value after another until one matches. Lowering keeps the
        // switch in one state, so one that waits for a test value becomes a chain of conditions.

        var saved = Variable( node.SwitchValue.Type, "switch" );
        var result = node.DefaultBody ?? Empty();

        for ( var index = node.Cases.Count - 1; index >= 0; index-- )
        {
            var test = node.Cases[index].TestValues
                .Select( Expression ( value ) => Equal( saved, value, false, node.Comparison ) )
                .Aggregate( OrElse );

            result = Condition( test, node.Cases[index].Body, result, node.Type );
        }

        return Visit( Block( node.Type, [saved], Assign( saved, node.SwitchValue ), result ) );
    }

    // Operators that can skip their right side

    private static Expression AndOr( BinaryExpression node, Expression left, Expression right )
    {
        var isAnd = node.NodeType == ExpressionType.AndAlso;

        if ( node.Type == typeof( bool ) && node.Method == null )
            return isAnd ? Condition( left, right, Constant( false ) ) : Condition( left, Constant( true ), right );

        var saved = Variable( left.Type, "left" );
        var other = Variable( right.Type, "right" );
        var none = Constant( null, node.Type.IsValueType && !IsNullable( node.Type ) ? typeof( object ) : node.Type );

        if ( node.Method == null )
        {
            // bool? && bool?, where false settles the result and null does not. When neither side
            // settles it, a null on either side makes the result null.

            return Block( node.Type, [saved, other],
                Assign( saved, left ),
                Condition(
                    Settles( saved ),
                    saved,
                    Block( node.Type,
                        Assign( other, right ),
                        Condition( OrElse( HasValue( saved ), Settles( other ) ), other, none ) ) ) );
        }

        var settles = node.Method.DeclaringType!.GetMethod(
            isAnd ? "op_False" : "op_True",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy,
            null,
            [node.Method.GetParameters()[0].ParameterType],
            null )!;

        if ( !node.IsLifted )
        {
            return Block( node.Type, [saved],
                Assign( saved, left ),
                Condition( Expression.Call( settles, saved ), saved, Expression.Call( node.Method, saved, right ), node.Type ) );
        }

        return Block( node.Type, [saved, other],
            Assign( saved, left ),
            Condition(
                HasValue( saved ),
                Condition(
                    Expression.Call( settles, Property( saved, "Value" ) ),
                    saved,
                    Block( node.Type,
                        Assign( other, right ),
                        Condition(
                            HasValue( other ),
                            Convert( Expression.Call( node.Method, Property( saved, "Value" ), Property( other, "Value" ) ), node.Type ),
                            none ) ) ),
                none ) );

        Expression Settles( Expression value )
        {
            var isTrue = Property( value, "Value" );
            return AndAlso( HasValue( value ), isAnd ? Not( isTrue ) : isTrue );
        }
    }

    private static Expression Coalesce( BinaryExpression node, Expression left, Expression right )
    {
        var saved = Variable( left.Type, "left" );

        var value = node.Conversion != null
            ? Invoke( node.Conversion, ConvertTo( saved, node.Conversion.Parameters[0].Type ) )
            : ConvertTo( saved, node.Type );

        // Not NotEqual, which would call an operator that the type defines

        var hasValue = IsNullable( saved.Type )
            ? HasValue( saved )
            : ReferenceNotEqual( saved, Constant( null, saved.Type ) );

        return Block( node.Type, [saved],
            Assign( saved, left ),
            Condition( hasValue, value, ConvertTo( right, node.Type ) ) );
    }

    private static bool IsNullable( Type type ) => Nullable.GetUnderlyingType( type ) != null;

    private static Expression HasValue( Expression value ) => Property( value, "HasValue" );

    private static Expression ConvertTo( Expression value, Type type ) => value.Type == type ? value : Convert( value, type );

    // Operands. Each has the values that it evaluates, and is built again from the saved ones.

    // They can nest as deep as the tree, and do not go through Visit, so each step checks the stack.

    private readonly record struct Operand( Expression[] Values, Func<Expression[], Expression> Build );

    private Operand Value( Expression node ) => StackGuard.HasRoom ? CreateValue( node ) : OnNewStack( CreateValue, node );

    private static T OnNewStack<T>( Func<Expression, T> create, Expression node ) => StackGuard.Run( () => create( node ) );

    private Operand CreateValue( Expression node )
    {
        // No field can hold a span, so what it is made from is saved in its place

        if ( node.Type.IsByRefLike )
        {
            switch ( node )
            {
                case MethodCallExpression call:
                    return Call( call );

                case NewExpression { Constructor: not null } created:
                    return New( created );

                case UnaryExpression unary:
                    return Combine( [Value( unary.Operand )], parts => unary.Update( parts[0] ) );

                case MemberExpression or IndexExpression:
                    return Place( node );
            }
        }

        return new Operand( [Visit( node )], static values => values[0] );
    }

    // Something that is written to or passed by reference. A copy would take the change, so only
    // what leads to it is saved.

    private Operand Place( Expression node ) => StackGuard.HasRoom ? CreatePlace( node ) : OnNewStack( CreatePlace, node );

    private Operand CreatePlace( Expression node )
    {
        switch ( node )
        {
            case MemberExpression { Expression: { } container } member:
                return Combine( [Container( container )], parts => member.Update( parts[0] ) );

            case IndexExpression { Object: { } container } index:
                return Combine( [Container( container ), .. index.Arguments.Select( Value )], parts => index.Update( parts[0], parts.Skip( 1 ) ) );

            case BinaryExpression { NodeType: ExpressionType.ArrayIndex } element:
                return Combine( [Value( element.Left ), Value( element.Right )], parts => element.Update( parts[0], null, parts[1] ) );

            case UnaryExpression { NodeType: ExpressionType.Unbox } unbox:
                return Combine( [Value( unbox.Operand )], parts => unbox.Update( parts[0] ) );

            case ParameterExpression or MemberExpression or IndexExpression:
                return new Operand( [], _ => node );

            default:
                return Value( node );
        }
    }

    // A method can change the struct that it is called on

    private Operand Container( Expression node ) => node.Type.IsValueType ? Place( node ) : Value( node );

    private Operand Call( MethodCallExpression node )
    {
        var arguments = Arguments( node.Arguments, node.Method.GetParameters() );

        return node.Object == null
            ? Combine( arguments, parts => node.Update( null, parts ) )
            : Combine( [Container( node.Object ), .. arguments], parts => node.Update( parts[0], parts.Skip( 1 ) ) );
    }

    private Operand New( NewExpression node ) => Combine( Arguments( node.Arguments, node.Constructor?.GetParameters() ), node.Update );

    private Operand[] Arguments( IReadOnlyList<Expression> arguments, ParameterInfo[] parameters )
    {
        return [.. arguments.Select( ( argument, i ) => parameters != null && parameters[i].ParameterType.IsByRef ? Place( argument ) : Value( argument ) )];
    }

    private static Operand Combine( Operand[] operands, Func<Expression[], Expression> build )
    {
        return new Operand( [.. operands.SelectMany( operand => operand.Values )], values =>
        {
            var parts = new Expression[operands.Length];
            var start = 0;

            for ( var index = 0; index < operands.Length; index++ )
            {
                var count = operands[index].Values.Length;

                parts[index] = Build( operands[index], values[start..(start + count)] );
                start += count;
            }

            return build( parts );
        } );

        static Expression Build( Operand operand, Expression[] values ) =>
            StackGuard.HasRoom ? operand.Build( values ) : BuildOnNewStack( operand, values );

        static Expression BuildOnNewStack( Operand operand, Expression[] values ) =>
            StackGuard.Run( () => operand.Build( values ) );
    }

    private Expression Save( Expression node, Operand[] operands, Func<Expression[], Expression> build )
    {
        var (values, combine) = Combine( operands, build );
        var suspends = Array.FindLastIndex( values, _matcher.HasMatch );

        // What is lowered keeps its own result, so it needs a variable only when something that
        // does need one comes after it.

        var last = suspends - 1;

        while ( last >= 0 && (IsFixed( values[last] ) || KeepsResult( values[last] ) || IsUnchanged( values, last, suspends )) )
            last--;

        if ( last < 0 )
            return combine( values );

        var variables = new List<ParameterExpression>();
        var body = new List<Expression>();

        for ( var index = 0; index <= last; index++ )
        {
            if ( IsFixed( values[index] ) || IsUnchanged( values, index, suspends ) )
                continue;

            var saved = Variable( values[index].Type, "operand" );

            variables.Add( saved );
            body.Add( Assign( saved, values[index] ) );
            values[index] = saved;
        }

        body.Add( combine( values ) );
        return Block( node.Type, variables, body );
    }

    // Always the same value, whenever it is evaluated. A span may not be, but no field can hold it.

    private static bool IsFixed( Expression value ) => value is ConstantExpression or DefaultExpression or LambdaExpression || value.Type.IsByRefLike;

    // A variable that nothing can assign until the last value that suspends is there. That is so when
    // only this block has it, and none of the values in between uses it, as in x + await y.

    private bool IsUnchanged( Expression[] values, int index, int suspends )
    {
        if ( values[index] is not ParameterExpression variable || !_declared.Contains( variable ) )
            return false;

        for ( var other = index + 1; other <= suspends; other++ )
        {
            if ( VariableFinder.MayUse( values[other], variable ) )
                return false;
        }

        // A lambda or another coroutine can assign it at any time

        return !(_kept ??= CellRewriter.FindKeptVariables( _expressions )).Contains( variable );
    }

    private bool KeepsResult( Expression value ) => (value is AwaitExpression || IsControlFlow( value )) && _matcher.HasMatch( value );

    private static bool IsControlFlow( Expression node ) =>
        node is BlockExpression or ConditionalExpression or LoopExpression or SwitchExpression or TryExpression;

    /// <summary>
    /// Tells if an expression uses a variable. It gives up on a large expression and says that it may, so
    /// that operands which nest deeply are not searched again at every level.
    /// </summary>
    private sealed class VariableFinder( ParameterExpression variable ) : DeepVisitor
    {
        private const int MaxNodes = 64;

        private int _count;
        private bool _mayUse;

        public static bool MayUse( Expression node, ParameterExpression variable )
        {
            var finder = new VariableFinder( variable );
            finder.Visit( node );

            return finder._mayUse;
        }

        public override Expression Visit( Expression node )
        {
            if ( _mayUse || node == null )
                return node;

            _mayUse = node == variable || ++_count > MaxNodes;

            return _mayUse ? node : base.Visit( node );
        }

        protected override Expression VisitExtension( Expression node )
        {
            return ExtensionReducer.CanReduce( node ) ? Visit( node.Reduce() ) : base.VisitExtension( node );
        }
    }

    /// <summary>
    /// Finds the expressions that lowering moves out of the expression they are in: what suspends,
    /// and the control flow that is split into states.
    /// </summary>
    /// <remarks>
    /// A nested coroutine is neither. It is lowered on its own, and evaluated in place.
    /// </remarks>
    private sealed class SuspensionMatcher : ExpressionMatcher
    {
        private readonly ExpressionMatcher _lowered;

        public SuspensionMatcher( ExpressionMatcher lowered )
            : base( node => node is AwaitExpression or YieldExpression || IsControlFlow( node ) )
        {
            _lowered = lowered;
        }

        public override Expression Visit( Expression node )
        {
            // Nothing suspends in what is not lowered, and most of a block is not

            return node == null || !_lowered.HasMatch( node ) ? node : base.Visit( node );
        }

        protected override Expression VisitExtension( Expression node )
        {
            return node is AsyncBlockExpression or EnumerableBlockExpression ? node : base.VisitExtension( node );
        }
    }
}
