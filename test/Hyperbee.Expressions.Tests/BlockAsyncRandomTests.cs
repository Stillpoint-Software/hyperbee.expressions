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

    // Fast is left out, because it gets some of these trees wrong without an await too

    public static IEnumerable<object[]> Parts =>
        from part in Enumerable.Range( 0, 5 )
        from compiler in new[] { CompilerType.System, CompilerType.Interpret, CompilerType.Hyperbee }
        select new object[] { part, compiler };

    [TestMethod]
    [DynamicData( nameof( Parts ) )]
    public async Task Block_ShouldEvaluateLikeTheSameRandomTreeWithoutAwaits( int part, CompilerType compiler )
    {
        var skipped = 0;

        for ( var seed = part * SeedsPerPart; seed < (part + 1) * SeedsPerPart; seed++ )
        {
            try
            {
                if ( await EvaluationTrace.IsAgreed( Build, compiler ) )
                    await EvaluationTrace.Verify( Build, compiler );
                else
                    skipped++;
            }
            catch ( Exception ex )
            {
                Assert.Fail( $"Seed {seed}: {ex}" );
            }

            Expression Build( EvaluationTrace trace ) => new Generator( seed, trace ).Create();
        }

        Assert.IsLessThan( SeedsPerPart / 5, skipped );
    }

    private sealed class Generator( int seed, EvaluationTrace trace )
    {
        private readonly Random _random = new( seed );
        private readonly ParameterExpression[] _variables = [Variable( typeof( int ), "x" ), Variable( typeof( int ), "y" )];
        private readonly ParameterExpression _array = Variable( typeof( int[] ), "array" );

        private int _step;

        public Expression Create() => Block(
            [.. _variables, _array],
            Assign( _variables[0], Constant( 1 ) ),
            Assign( _variables[1], Constant( 2 ) ),
            Assign( _array, NewArrayInit( typeof( int ), Constant( 1 ), Constant( 2 ), Constant( 3 ) ) ),
            trace.Await( "start", 0 ),
            Number( 4 ),
            trace.Join( _variables[0], Number( 4 ), Add( _variables[1], ArrayIndex( _array, Constant( 1 ) ) ) ) );

        private bool Chance( int count ) => _random.Next( count ) == 0;
        private string Step() => $"s{_step++}";
        private ParameterExpression Any() => _variables[_random.Next( 2 )];
        private Expression Element( int depth ) => ArrayAccess( _array, And( Number( depth ), Constant( 1 ) ) );

        private Expression Number( int depth )
        {
            depth--;

            if ( depth <= 0 )
            {
                return _random.Next( 5 ) switch
                {
                    0 => Constant( _random.Next( 4 ) ),
                    1 => Any(),
                    2 => trace.Run( Step(), _random.Next( 4 ) ),
                    _ => trace.AwaitOf( Step(), Chance( 2 ) ? Any() : Constant( _random.Next( 4 ) ) )
                };
            }

            switch ( _random.Next( 26 ) )
            {
                case 0 or 1:
                    return Add( Number( depth ), Number( depth ) );
                case 2:
                    return Divide( Number( depth ), Number( depth ) ); // may throw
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
                    var again = Any();
                    return Block( [again], Assign( again, Constant( _random.Next( 4 ) ) ), Statement( depth ), Number( depth ) );
                case 14:
                    return Switch( Number( depth ), Number( depth ),
                        SwitchCase( Number( depth ), Constant( 1 ), Constant( 2 ) ),
                        SwitchCase( Number( depth ), Chance( 2 ) ? Constant( 3 ) : Number( depth - 1 ) ) );
                case 15:
                    return TryCatch( Number( depth ), Catch( typeof( DivideByZeroException ), Number( depth ) ) );
                case 16:
                    return TryFinally( Number( depth ), Statement( depth ) );
                case 17:
                    return TryCatchFinally( Number( depth ), Statement( depth ), Catch( typeof( InvalidOperationException ), Number( depth ) ) );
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
                default:
                    return Chance( 4 ) ? trace.Fail() : trace.RunOf( Step(), Number( depth ) );
            }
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
