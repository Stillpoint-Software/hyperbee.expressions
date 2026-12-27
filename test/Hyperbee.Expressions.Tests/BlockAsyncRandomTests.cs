using System.Linq.Expressions;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// Compares random trees in the way that <see cref="BlockAsyncEvaluationTests"/> compares the
/// ones it lists. A seed always gives the same tree, so a failure can be repeated.
/// </summary>
[TestClass]
public class BlockAsyncRandomTests
{
    private const int SeedsPerPart = 20;

    // System gets some of these trees wrong, such as the one of seed 390. In 3,000 of them,
    // Interpret was never the only one with its result.

    private const CompilerType Reference = CompilerType.Interpret;

    // Fast is left out, because it gets some of these trees wrong without an await too

    public static IEnumerable<object[]> Parts =>
        from part in Enumerable.Range( 0, 5 )
        from compiler in new[] { CompilerType.System, CompilerType.Interpret, CompilerType.Hyperbee }
        select new object[] { part, compiler };

    [TestMethod]
    [DynamicData( nameof( Parts ) )]
    public async Task Block_ShouldEvaluateLikeTheSameRandomTreeWithoutAwaits( int part, CompilerType compiler )
    {
        for ( var seed = part * SeedsPerPart; seed < (part + 1) * SeedsPerPart; seed++ )
        {
            try
            {
                // System and Interpret get some trees wrong without an await too, when a variable
                // is declared again inside its scope. They get the tree without that instead.

                var canRedeclare = compiler == CompilerType.Hyperbee || await EvaluationTrace.IsAgreed( Build( true ), compiler, Reference );

                await EvaluationTrace.Verify( Build( canRedeclare ), compiler, reference: Reference );
            }
            catch ( Exception ex )
            {
                Assert.Fail( $"Seed {seed}: {ex}" );
            }

            Func<EvaluationTrace, Expression> Build( bool canRedeclare ) => trace => new Generator( seed, trace, canRedeclare, CanFilter( compiler ) ).Create();
        }
    }

    // The enumerable block stops where the plain tree throws, so both run the same finally blocks

    [TestMethod]
    [DynamicData( nameof( Parts ) )]
    public async Task Dispose_ShouldRunWhatIsPending_InARandomTree( int part, CompilerType compiler )
    {
        for ( var seed = part * SeedsPerPart; seed < (part + 1) * SeedsPerPart; seed++ )
        {
            var stop = 1 + seed % 19;

            try
            {
                await EvaluationTrace.VerifyDispose( trace => new Generator( seed, trace, canRedeclare: false, canFilter: CanFilter( compiler ) ).Create(), compiler, stop, Reference );
            }
            catch ( Exception ex )
            {
                Assert.Fail( $"Seed {seed}, stop {stop}: {ex}" );
            }
        }
    }

    // .NET's interpreter skips a filter when an operation with two operands or more fails

    private static bool CanFilter( CompilerType compiler ) => compiler != CompilerType.Interpret;

    private sealed class Generator( int seed, EvaluationTrace trace, bool canRedeclare, bool canFilter )
    {
        private readonly Random _random = new( seed );
        private readonly ParameterExpression[] _variables = [Variable( typeof( int ), "x" ), Variable( typeof( int ), "y" )];
        private readonly ParameterExpression _array = Variable( typeof( int[] ), "array" );

        private readonly ParameterExpression _kept = Variable( typeof( List<Func<int>> ), "kept" );

        // Written when the loops around count with both of the variables

        private readonly ParameterExpression _spare = Variable( typeof( int ), "spare" );

        // What a loop counts with can be read in its body, but not written, so that it ends

        private readonly List<ParameterExpression> _readOnly = [];

        private int _step;

        public Expression Create() => Block(
            [.. _variables, _array, _kept, _spare],
            Assign( _kept, New( _kept.Type ) ),
            Assign( _spare, Constant( 0 ) ),
            Assign( _variables[0], Constant( 1 ) ),
            Assign( _variables[1], Constant( 2 ) ),
            Assign( _array, NewArrayInit( typeof( int ), Constant( 1 ), Constant( 2 ), Constant( 3 ) ) ),
            trace.Await( "start", 0 ),
            Number( 4 ),
            trace.Join(
                trace.Join( _variables[0], Number( 4 ), Add( _variables[1], ArrayIndex( _array, Constant( 1 ) ) ) ),
                Call( EvaluationTrace.Method( nameof( EvaluationTrace.RunAll ) ), _kept ),
                _variables[0] ) );

        private bool Chance( int count ) => _random.Next( count ) == 0;
        private string Step() => $"s{_step++}";

        private ParameterExpression Any()
        {
            var writable = _variables.Except( _readOnly ).ToArray();
            return writable.Length == 0 ? _spare : writable[_random.Next( writable.Length )];
        }

        private Expression Read()
        {
            var index = _random.Next( _variables.Length + _readOnly.Count );
            return index < _variables.Length ? _variables[index] : _readOnly[index - _variables.Length];
        }

        private Expression Element( int depth ) => ArrayAccess( _array, And( Number( depth ), Constant( 1 ) ) );

        private Expression Number( int depth )
        {
            depth--;

            if ( depth <= 0 )
            {
                return _random.Next( 5 ) switch
                {
                    0 => Constant( _random.Next( 4 ) ),
                    1 => Read(),
                    2 => trace.Run( Step(), _random.Next( 4 ) ),
                    _ => trace.AwaitOf( Step(), Chance( 2 ) ? Read() : Constant( _random.Next( 4 ) ) )
                };
            }

            switch ( _random.Next( 54 ) )
            {
                case 0 or 1:
                    return Add( Number( depth ), Number( depth ) );
                case 2:
                    return trace.IsCalm ? Subtract( Number( depth ), Number( depth ) ) : Divide( Number( depth ), Number( depth ) ); // may throw
                case 3 or 4:
                    return Assign( Any(), Number( depth ) );
                case 5:
                    return AddAssign( Any(), Number( depth ) );
                case 6:
                    return AddAssign( Element( depth ), Number( depth ) );
                case 7:
                    return Assign( Element( depth ), Number( depth ) );
                case 8:
                    return PostIncrementAssign( Chance( 2 ) ? Any() : Element( depth ) );
                case 9 or 10:
                    return Condition( Test( depth ), Number( depth ), Chance( 4 ) ? Default( typeof( int ) ) : Number( depth ) );
                case 11 or 12:
                    return Block( Statement( depth ), Statement( depth ), Number( depth ) );
                case 13:
                    var again = Again( Any() );
                    return Block( [again], Assign( again, Constant( _random.Next( 4 ) ) ), Statement( depth ), Number( depth ) );
                case 14:
                    return Switch( Number( depth ), Number( depth ),
                        SwitchCase( Number( depth ), Constant( 1 ), Constant( 2 ) ),
                        SwitchCase( Number( depth ), Chance( 2 ) ? Constant( 3 ) : Number( depth - 1 ) ) );
                case 15:
                    return TryCatch( Number( depth ), Catch( typeof( DivideByZeroException ), Number( depth ) ) );
                case 16:
                    return Finally( Number( depth ), depth );
                case 17:
                    return Finally( TryCatch( Number( depth ), Catch( typeof( InvalidOperationException ), Number( depth ) ) ), depth );
                case 18:
                    return Coalesce( Nullable( depth ), Number( depth ) );
                case 19:
                    return Property( trace.Join( Number( depth ), Number( depth ), Number( depth ) ), "Length" );
                case 20:
                    return Loop( depth );
                case 21:
                    return ArrayIndex( NewArrayInit( typeof( int ), Number( depth ), Number( depth ) ), And( Number( depth ), Constant( 1 ) ) );
                case 22:
                    return trace.AwaitOf( Step(), Number( depth ) );
                case 23:
                    return trace.Nested( Number( depth ) );
                case 24:
                    var changed = Any();
                    return Invoke( Lambda( AddAssign( changed, trace.RunOf( Step(), Any() ) ) ) );
                case 25 or 26:
                    return ForEachLoop( depth );
                case 27:
                    return ForLoop( depth );
                case 28:
                    return WhileLoop( depth );
                case 29:
                    return UsingBlock( depth );
                case 30 or 31 or 32:
                    return Keep();
                case 33:
                    return MapItems( depth );
                case 34:
                    return ReduceItems( depth );
                case 35 or 36:
                    return TryCatch(
                        TryCatch( Number( depth ), Catch( trace.AnyException, Block( Statement( depth ), Rethrow( typeof( int ) ) ) ) ),
                        Catch( typeof( InvalidOperationException ), Number( depth ) ) );
                case 37:
                    return Filtered( depth );
                case 38 or 39:
                    return JumpBack( depth );
                case 40 or 41:
                    return JumpOut( Number( depth ), depth );
                case 42 or 43 or 44:
                    var end = Label( typeof( int ), "end" );
                    return Block(
                        Finally( Block( IfThen( Test( depth ), Return( end, Number( depth ) ) ), Number( depth ) ), depth ),
                        Label( end, Number( depth ) ) );
                case 45:
                    var caught = Label( "caught" );
                    return Block(
                        Finally( TryCatch( Number( depth ), Catch( trace.AnyException, Block( IfThen( Test( depth ), Goto( caught ) ), Number( depth ) ) ) ), depth ),
                        Statement( depth ),
                        Label( caught ),
                        Number( depth ) );
                case 46:
                    return Convert( Add( Convert( Number( depth ), typeof( long ) ), Convert( Number( depth ), typeof( long ) ) ), typeof( int ) );
                case 47:
                    var pair = Variable( typeof( KeyValuePair<int, object> ), "pair" );
                    return Block( [pair],
                        Assign( pair, New( pair.Type.GetConstructors()[0], Number( depth ), Convert( Number( depth ), typeof( object ) ) ) ),
                        Statement( depth ),
                        Add( Property( pair, "Key" ), Convert( Property( pair, "Value" ), typeof( int ) ) ) );
                case 48 or 49:
                    return Block( IfThenElse( Test( depth ), Statement( depth ), Finally( Statement( depth ), depth ) ), Number( depth ) );
                default:
                    return Chance( 4 ) ? trace.Fail() : trace.RunOf( Step(), Number( depth ) );
            }
        }

        // What a finally does is not stopped, because an enumerable that is disposed runs it to its end

        private Expression Finally( Expression body, int depth ) => TryFinally( body, trace.Calm( () => Statement( depth ) ) );

        private Expression Filtered( int depth )
        {
            var error = Variable( trace.AnyException, "error" );
            var length = Property( Property( error, "Message" ), "Length" );

            var body = Number( depth );
            var handler = Add( Number( depth ), length );
            var filter = LessThan( length, Constant( Chance( 2 ) ? 10 : 1000 ) );

            return TryCatch( body, Catch( error, handler, canFilter ? filter : null ) );
        }

        private Expression JumpBack( int depth )
        {
            var count = Variable( typeof( int ), "count" );
            var again = Label( "again" );

            return Block( [count],
                Assign( count, Constant( 0 ) ),
                Label( again ),
                Statement( depth ),
                IfThen( AndAlso( LessThan( PreIncrementAssign( count ), Constant( 3 ) ), Test( depth ) ), Goto( again ) ),
                Number( depth ) );
        }

        private Expression JumpOut( Expression value, int depth )
        {
            var end = Label( typeof( int ), "end" );
            return Block( IfThen( Test( depth ), Return( end, value ) ), Statement( depth ), Label( end, Number( depth ) ) );
        }

        private Expression Loop( int depth )
        {
            var count = Variable( typeof( int ), "count" );
            var done = Label( typeof( int ), "done" );
            var next = Label( "next" );

            return Block( [count],
                Assign( count, Constant( 0 ) ),
                Expression.Loop(
                    Block(
                        IfThen( GreaterThan( PreIncrementAssign( count ), Constant( 3 ) ), Break( done, Number( depth ) ) ),
                        IfThen( Test( depth ), Chance( 2 ) ? Continue( next ) : Break( done, Number( depth ) ) ),
                        Statement( depth ) ),
                    done,
                    next ) );
        }

        // A variable that a loop declares is a new object, or one that is declared around it too

        private ParameterExpression Declared( string name ) => Chance( 3 ) ? Again( _variables[_random.Next( 2 )] ) : Variable( typeof( int ), name );

        private ParameterExpression Again( ParameterExpression variable ) => canRedeclare ? variable : Variable( variable.Type, variable.Name );

        private Expression ForEachLoop( int depth )
        {
            var item = Declared( "item" );
            var items = NewArrayInit( typeof( int ), Number( depth - 1 ), Constant( 5 ), Number( depth - 1 ) );

            return Block( ExpressionExtensions.ForEach( items, item, Body( item, depth ) ), Number( depth ) );
        }

        private Expression ForLoop( int depth )
        {
            var index = Declared( "index" );

            return Block(
                ExpressionExtensions.For( [index], Assign( index, Constant( 0 ) ), LessThan( index, Constant( 3 ) ), PreIncrementAssign( index ), Body( index, depth ) ),
                Number( depth ) );
        }

        private Expression WhileLoop( int depth )
        {
            var count = Variable( typeof( int ), "count" );

            return Block( [count],
                Assign( count, Constant( 0 ) ),
                ExpressionExtensions.While( LessThan( PreIncrementAssign( count ), Constant( 4 ) ), Body( count, depth ) ),
                Number( depth ) );
        }

        private LoopBody Body( ParameterExpression variable, int depth ) => ( breakLabel, continueLabel ) =>
        {
            _readOnly.Add( variable );

            // A variable that each pass declares

            var local = Variable( typeof( int ), "local" );
            var value = Number( depth - 1 );
            _readOnly.Add( local );

            var body = Block( [local],
                Assign( local, value ),
                Chance( 2 ) ? Keep() : Empty(),
                IfThen( Test( depth - 1 ), Chance( 2 ) ? Continue( continueLabel ) : Break( breakLabel ) ),
                Statement( depth ),
                Chance( 2 ) ? Keep() : Empty() );

            _readOnly.RemoveRange( _readOnly.Count - 2, 2 );
            return body;
        };

        private Expression UsingBlock( int depth )
        {
            var resource = Variable( typeof( EvaluationResource ), "resource" );

            return ExpressionExtensions.Using(
                resource,
                New( typeof( EvaluationResource ).GetConstructors()[0], Constant( trace ), Constant( Step() ), Number( depth ) ),
                Add( Number( depth ), Field( resource, "Value" ) ) );
        }

        private Expression MapItems( int depth ) => Call(
            typeof( Enumerable ), nameof( Enumerable.Sum ), null,
            Lab.ExpressionExtensions.Map( Items( depth ), ( item, index ) => WithReadOnly( [item, index], depth ) ) );

        private Expression ReduceItems( int depth ) => Lab.ExpressionExtensions.Reduce(
            Items( depth ), Number( depth - 1 ), ( sum, item, index ) => WithReadOnly( [sum, item, index], depth ) );

        private Expression Items( int depth ) => NewArrayInit( typeof( int ), Number( depth - 1 ), Constant( 5 ) );

        private Expression WithReadOnly( ParameterExpression[] variables, int depth )
        {
            _readOnly.AddRange( variables );
            var body = Block( Chance( 2 ) ? Keep() : Empty(), Number( depth ) );
            _readOnly.RemoveRange( _readOnly.Count - variables.Length, variables.Length );
            return body;
        }

        // A lambda that outlives the pass and the block that it is made in

        private Expression Keep()
        {
            Expression body = Chance( 3 ) ? AddAssign( _variables[_random.Next( 2 )], Constant( 1 ) ) : Add( Read(), Read() );
            return Block( Call( _kept, "Add", null, Lambda<Func<int>>( body ) ), Constant( 1 ) );
        }

        private Expression Nullable( int depth ) =>
            Condition( Test( depth ), Convert( Number( depth ), typeof( int? ) ), Constant( null, typeof( int? ) ) );

        private Expression Test( int depth )
        {
            depth--;

            return depth <= 0 ? LessThan( Number( 1 ), Number( 1 ) ) : _random.Next( 6 ) switch
            {
                0 or 1 => AndAlso( Test( depth ), Test( depth ) ),
                2 or 3 => OrElse( Test( depth ), Test( depth ) ),
                4 => Not( Test( depth ) ),
                _ => LessThan( Number( depth ), Number( depth ) )
            };
        }

        private Expression Statement( int depth ) => _random.Next( 5 ) switch
        {
            0 => IfThen( Test( depth ), Number( depth ) ),
            1 => IfThenElse( Test( depth ), Number( depth ), Number( depth ) ),
            2 => Block( typeof( void ), Number( depth ) ),
            3 => Empty(),
            _ => Number( depth )
        };
    }
}
