using System.Collections;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.Tests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;
using LabExtensions = Hyperbee.Expressions.Lab.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// Less common ways to use the custom expressions, each with the result that it should have.
/// </summary>
[TestClass]
public class ExpressionCaseTests
{
    private static readonly Dictionary<string, (Func<Expression> Build, object Expected)> Cases = new()
    {
        // ForEach converts an item to the type of the element, as C# does

        ["foreach, long over int[]"] = (() => Concat<long>( new[] { 1, 2 } ), "12"),
        ["foreach, int over a list of long"] = (() => Concat<int>( new List<long> { 1, 2 } ), "12"),
        ["foreach, int? over int[]"] = (() => Concat<int?>( new[] { 1, 2 } ), "12"),
        ["foreach, int over int?[]"] = (() => Concat<int>( new int?[] { 1, 2 } ), "12"),
        ["foreach, int over a string"] = (() => Concat<int>( "ab" ), "9798"),
        ["foreach, enum over int[]"] = (() => Concat<DayOfWeek>( new[] { 1, 2 } ), "MondayTuesday"),
        ["foreach, int over an ArrayList"] = (() => Concat<int>( new ArrayList { 1, 2 } ), "12"),
        ["foreach, string over object[]"] = (() => Concat<string>( new object[] { "a", "b" } ), "ab"),
        ["foreach, a conversion that a type defines"] = (() => Concat<Money>( new[] { 1, 2 } ), "$1$2"),
        ["foreach, long over int[], with an await"] = (() =>
        {
            var item = Variable( typeof( long ), "item" );
            var sum = Variable( typeof( long ), "sum" );
            return BlockAsync( [sum], ForEach( Constant( new[] { 1, 2 } ), item, AddAssign( sum, Add( item, Convert( Later( 1 ), typeof( long ) ) ) ) ), sum );
        }, 5L),

        // For can leave out what C# can

        ["for, no start"] = (() => Count( i => For( null, LessThan( i, Constant( 3 ) ), PreIncrementAssign( i ), Empty() ) ), 3),
        ["for, no step"] = (() => Count( i => For( Assign( i, Constant( 0 ) ), LessThan( i, Constant( 3 ) ), null, PreIncrementAssign( i ) ) ), 3),
        ["for, no variables"] = (() => Count( i => For( (IEnumerable<ParameterExpression>) null, Assign( i, Constant( 0 ) ), LessThan( i, Constant( 3 ) ), PreIncrementAssign( i ), Empty() ) ), 3),

        // Inject

        ["inject, default of a derived type"] = (() => Name( Inject<IService>( Services(), null, New( typeof( Service ) ) ) ), "service"),
        ["inject, default with an await"] = (() => BlockAsync( Name( Inject<IService>( Services(), null, Await( Constant( Task.FromResult( new Service() ) ) ) ) ) ), "service"),
        ["inject, type with its own !="] = (() => Name( Inject<Service>( Services( new Service() ) ) ), "service"),
        ["inject, keyed, type with its own !="] = (() => Name( Inject<Service>( Services( new Service(), "key" ), "key" ) ), "service"),
        ["inject, struct"] = (() => Inject( typeof( int ), Services( 5 ), null, Constant( 3 ) ), 5),
        ["inject, struct that is missing"] = (() => Inject( typeof( int ), Services(), null, Constant( 3 ) ), 3),
        ["inject, struct that is null"] = (() => Inject( typeof( int? ), Services(), null, Constant( 3 ) ), 3),
        ["inject, keyed struct"] = (() => Inject( typeof( int ), Services( 5, "key" ), "key" ), 5),
        ["inject, struct, missing without a default"] = (() => Inject( typeof( int ), Services() ), typeof( InvalidOperationException )),

        // Debug and Json

        ["debug, a delegate that returns a value"] = (() => Block( Debug( (Func<int, int>) (value => value), Constant( 2 ) ), Constant( 1 ) ), 1),
        ["debug, a delegate that returns a value, condition"] = (() => Block( Debug( (Func<int, int>) (value => value), Constant( true ), Constant( 2 ) ), Constant( 1 ) ), 1),
        ["json, derived stream"] = (() => BlockAsync( LabExtensions.Json( New( typeof( MemoryStream ).GetConstructor( [typeof( byte[] )] )!, Constant( "5"u8.ToArray() ) ), typeof( int ) ) ), 5),

        // Await has the result of Task<T>, whatever type derives from it

        ["await, a task that derives from Task<T>"] = (() => BlockAsync( Await( Call( typeof( NumberTask ), "Start", null ) ) ), 7),
        ["await, a task with other type arguments"] = (() => BlockAsync( Await( Call( typeof( NamedTask<string, int> ), "Start", null, Constant( 8 ) ) ) ), 8),
        ["await, a derived task outside a block"] = (() => Await( Call( typeof( NumberTask ), "Start", null ) ), 7),

        // A fault handler runs only after an exception, which goes on

        ["fault, exception"] = (() => Traced( t => TryCatch( TryFault( Block( Later( 1 ), Fail(), Constant( 1 ) ), t( "fault" ) ), Catch( typeof( InvalidOperationException ), Block( t( "catch" ), Constant( 9 ) ) ) ) ), "fault catch 9"),
        ["fault, no exception"] = (() => Traced( t => TryFault( Later( 1 ), t( "fault" ) ) ), "1"),
        ["fault, void"] = (() => Traced( t => Block( TryFault( Block( typeof( void ), Later( 1 ) ), t( "fault" ) ), Constant( 2 ) ) ), "2"),
        ["fault, await in the handler"] = (() => Traced( t => TryCatch( TryFault( Block( Fail(), Constant( 1 ) ), Block( Later( 1 ), t( "fault" ) ) ), Catch( typeof( InvalidOperationException ), Constant( 9 ) ) ) ), "fault 9"),
        ["fault, jump"] = (() => Traced( t =>
        {
            var end = Label( typeof( int ) );
            return Block( TryFault( Block( Later( 1 ), Return( end, Constant( 4 ) ) ), t( "fault" ) ), Label( end, Constant( 5 ) ) );
        } ), "4"),

        // A span stays a local

        ["span, no await"] = (() => { var span = Span(); return BlockAsync( [span], AssignText( span ), Property( span, "Length" ) ); }, 3),
        ["span, await before and after"] = (() =>
        {
            var span = Span();
            var length = Variable( typeof( int ), "length" );
            return BlockAsync( [span, length], Later( 1 ), AssignText( span ), Assign( length, Property( span, "Length" ) ), Later( 1 ), length );
        }, 3),
        ["span, in a block with an await"] = (() => { var span = Span(); return BlockAsync( Block( [span], Later( 1 ), AssignText( span ), Property( span, "Length" ) ) ); }, 3),
        ["span, in an enumerable"] = (() => { var span = Span(); return Call( typeof( Enumerable ), "Sum", null, BlockEnumerable( [span], YieldReturn( Constant( 1 ) ), AssignText( span ), YieldReturn( Block( Constant( 2 ) ) ) ) ); }, 3),

        // One that is used only before an await or a yield ends there, wherever it is declared

        ["span, element in a yield"] = (() => Items( span => [AssignText( span ), YieldReturn( At( span, 0 ) )] ), "a"),
        ["span, element in an await"] = (() => { var span = Span(); return BlockAsync( [span], AssignText( span ), Later( Property( span, "Length" ) ) ); }, 3),
        ["span, element in an await's operand"] = (() => { var span = Span(); return BlockAsync( [span], AssignText( span ), Add( Property( span, "Length" ), Later( Property( span, "Length" ) ) ) ); }, 6),
        ["span, element in a yield in a nested block"] = (() => Items( _ => { var span = Span(); return [Block( [span], AssignText( span ), YieldReturn( At( span, 1 ) ) ), YieldReturn( Constant( 'x' ) )]; } ), "bx"),
        ["span, set again after a yield"] = (() => Items( span => [AssignText( span ), YieldReturn( At( span, 0 ) ), AssignText( span, "xyz" ), YieldReturn( At( span, 1 ) )] ), "ay"),
        ["span, set again after an await"] = (() => { var span = Span(); return BlockAsync( [span], AssignText( span ), Later( Property( span, "Length" ) ), AssignText( span, "wxyz" ), Later( Property( span, "Length" ) ) ); }, 4),
        ["span, yield in a condition"] = (() => Items( span => [AssignText( span ), IfThenElse( Equal( At( span, 0 ), Constant( 'x' ) ), YieldReturn( At( span, 1 ) ), YieldReturn( At( span, 2 ) ) )] ), "c"),
        ["span, set in both branches after a yield"] = (() => Items( span => [AssignText( span ), YieldReturn( At( span, 0 ) ), IfThenElse( Equal( Text(), Constant( "abc" ) ), AssignText( span, "x" ), AssignText( span, "y" ) ), YieldReturn( At( span, 0 ) )] ), "ax"),
        ["span, yield in a switch"] = (() => Items( span => [AssignText( span ), Switch( Property( span, "Length" ), YieldReturn( At( span, 0 ) ), SwitchCase( YieldReturn( At( span, 1 ) ), Constant( 3 ) ) )] ), "b"),
        ["span, set in each round of a loop"] = (() => Items( span => [Rounds( i => Block( AssignText( span ), YieldReturn( At( span, i ) ) ) )] ), "abc"),
        ["span, set in each round, skipping one"] = (() => Items( span => [Rounds( ( i, next ) => Block( AssignText( span ), IfThen( Equal( At( span, i ), Constant( 'b' ) ), Goto( next ) ), YieldReturn( At( span, i ) ) ) )] ), "ac"),
        ["span, used by a loop after a yield"] = (() => Items( span => [AssignText( span ), YieldReturn( At( span, 0 ) ), AssignText( span, "xyz" ), LastOf( span ), YieldReturn( Constant( 'e' ) )] ), "ae"),
        ["span, yield in a try"] = (() => Items( span => [YieldReturn( Constant( 'x' ) ), AssignText( span ), TryFinally( YieldReturn( At( span, 0 ) ), Empty() ), YieldReturn( Constant( 'y' ) )] ), "xay"),
        ["span, yield in a nested try"] = (() => Items( span => [YieldReturn( Constant( 'x' ) ), TryFinally( Block( AssignText( span ), TryFinally( YieldReturn( At( span, 0 ) ), Empty() ), YieldReturn( Constant( 'y' ) ) ), Empty() )] ), "xay"),
        ["span, set in a finally"] = (() => Items( span => [AssignText( span ), TryFinally( YieldReturn( At( span, 0 ) ), Block( AssignText( span, "xyz" ), YieldReturn( At( span, 2 ) ) ) )] ), "az"),
        ["span, await in a catch"] = (() => { var span = Span(); return BlockAsync( [span], TryCatch( Block( AssignText( span ), Later( Property( span, "Length" ) ), Fail(), Constant( 1 ) ), Catch( typeof( InvalidOperationException ), Block( AssignText( span, "wxyz" ), Later( Property( span, "Length" ) ) ) ) ) ); }, 4),
        ["span, never set before its last yield"] = (() => Items( span => [IfThen( Equal( Property( span, "Length" ), Constant( 0 ) ), YieldReturn( Constant( 'n' ) ) )] ), "n"),
        ["span, around a nested block"] = (() => { var span = Span(); var task = Variable( typeof( Task<int> ), "task" ); return BlockAsync( [span, task], AssignText( span ), Assign( task, BlockAsync( Later( 1 ) ) ), Later( Property( span, "Length" ) ) ); }, 3),
        ["span, two at once"] = (() => { var other = Span(); return Items( span => [Block( [other], AssignText( span ), AssignText( other, "xyz" ), YieldReturn( At( span, 0 ) ), YieldReturn( At( Assign( other, Slice( "uvw" ) ), 1 ) ) )] ); }, "av"),
        ["span, value of a condition with a yield"] = (() => Items( span => [Assign( span, Condition( Equal( Text(), Constant( "abc" ) ), Block( YieldReturn( Constant( 'x' ) ), Slice( "abc" ) ), Slice( "d" ) ) ), YieldReturn( At( span, 0 ) )] ), "xa"),
        ["span, set last before an await of an object"] = (() => { var span = Span(); return BlockAsync( [span], Block( typeof( object ), AssignText( span ), Later( Property( span, "Length" ) ), AssignText( span ), Convert( Later( Property( span, "Length" ) ), typeof( object ) ) ) ); }, 3),

        // Refused, with an error that says why. C# refuses these too.

        ["span, kept across an await"] = (() => { var span = Span(); return BlockAsync( [span], AssignText( span ), Later( 1 ), Property( span, "Length" ) ); }, typeof( InvalidOperationException )),
        ["span, two yields"] = (() => Items( span => [AssignText( span ), YieldReturn( At( span, 0 ) ), YieldReturn( At( span, 1 ) )] ), typeof( InvalidOperationException )),
        ["span, argument before an await"] = (() => { var span = Span(); return BlockAsync( [span], AssignText( span ), Call( typeof( ExpressionCaseTests ), nameof( CharAt ), null, span, Later( 1 ) ) ); }, typeof( InvalidOperationException )),
        ["span, kept in a loop"] = (() => Items( span => [AssignText( span ), Rounds( i => YieldReturn( At( span, i ) ) )] ), typeof( InvalidOperationException )),
        ["span, set in one branch after a yield"] = (() => Items( span => [AssignText( span ), YieldReturn( At( span, 0 ) ), IfThen( Equal( Text(), Constant( "x" ) ), AssignText( span ) ), YieldReturn( At( span, 0 ) )] ), typeof( InvalidOperationException )),
        ["span, used in a finally"] = (() => Items( span => [AssignText( span ), TryFinally( YieldReturn( At( span, 0 ) ), Property( span, "Length" ) )] ), typeof( InvalidOperationException )),
        ["span, used in a catch"] = (() => { var span = Span(); return BlockAsync( [span], AssignText( span ), TryCatch( Later( Property( span, "Length" ) ), Catch( typeof( Exception ), Property( span, "Length" ) ) ) ); }, typeof( InvalidOperationException )),
        ["await in a filter"] = (() => BlockAsync( TryCatch( Later( 1 ), Catch( typeof( Exception ), Constant( 2 ), Equal( Later( 1 ), Constant( 1 ) ) ) ) ), typeof( InvalidOperationException ))
    };

    private static bool IsGap( string name, CompilerType compiler ) =>
        name.StartsWith( "span" ) && compiler == CompilerType.Interpret && Cases[name].Expected is not Type;

    public static IEnumerable<object[]> Data =>
        from name in Cases.Keys
        from compiler in Enum.GetValues<CompilerType>()
        select new object[] { name, compiler };

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public async Task Expression_ShouldHaveTheResult( string name, CompilerType compiler )
    {
        if ( IsGap( name, compiler ) )
            Assert.Inconclusive( "The interpreter can't call a method that returns a span." );

        var (build, expected) = Cases[name];

        if ( expected is Type error )
        {
            var thrown = await Assert.ThrowsAsync<Exception>( Run );
            Assert.AreEqual( error, thrown.GetType(), $"{thrown}" );
            return;
        }

        Assert.AreEqual( expected, await Run() );

        async Task<object> Run()
        {
            var value = Lambda<Func<object>>( Convert( build(), typeof( object ) ) ).Compile( compiler )();

            if ( value is not Task task )
                return value;

            await task.WaitAsync( TimeSpan.FromSeconds( 10 ) );
            return ((dynamic) task).Result;
        }
    }

    [TestMethod]
    [DataRow( true, true )]
    [DataRow( true, false )]
    [DataRow( false, true )]
    [DataRow( false, false )]
    public async Task Span_ShouldBeALocal_WithAnyOptions( bool optimize, bool emitIntoType )
    {
        var options = new ExpressionRuntimeOptions { Optimize = optimize, EmitMoveNextIntoType = emitIntoType };
        var span = Span();
        var sum = Variable( typeof( int ), "sum" );

        var async = BlockAsync( new[] { span, sum },
            [Rounds( i => Block( AssignText( span ), IfThen( Equal( At( span, i ), Constant( 'b' ) ), Later( 1 ) ), AssignText( span, "wxyz" ), AddAssign( sum, Later( Property( span, "Length" ) ) ) ) ), sum],
            options );

        var items = BlockEnumerable( new[] { span }, [Rounds( i => Block( AssignText( span ), YieldReturn( At( span, i ) ) ) )], options );

        foreach ( var compiler in new[] { CompilerType.Fast, CompilerType.System, CompilerType.Hyperbee } )
        {
            Assert.AreEqual( 12, await Lambda<Func<Task<int>>>( async ).Compile( compiler )().WaitAsync( TimeSpan.FromSeconds( 10 ) ) );
            Assert.AreEqual( "abc", string.Concat( Lambda<Func<IEnumerable<char>>>( items ).Compile( compiler )() ) );
        }
    }

    [TestMethod]
    public void SpanUsedInALambda_ShouldBeRefused() =>
        AssertRefused( "used in a lambda", span => Invoke( Lambda<Func<int>>( Property( span, "Length" ) ) ) );

    [TestMethod]
    public void SpanUsedInANestedBlock_ShouldBeRefused() =>
        AssertRefused( "used in a lambda or a nested async or enumerable block", span => Await( BlockAsync( Later( Property( span, "Length" ) ) ) ) );

    [TestMethod]
    public void SpanKeptAcrossAnAwait_ShouldBeRefused() =>
        AssertRefused( "The variable 'span' of type System.ReadOnlySpan`1[System.Char] can't be kept across an await or a yield.", span => Add( Later( 1 ), Property( span, "Length" ) ) );

    private static void AssertRefused( string reason, Func<ParameterExpression, Expression> use )
    {
        var span = Span();
        var block = BlockAsync( [span], AssignText( span ), Later( use( span ) ) );
        var error = Assert.ThrowsExactly<InvalidOperationException>( () => block.Reduce() );

        Assert.Contains( reason, error.InnerException!.Message );
    }

    private static Expression Concat<T>( object items )
    {
        var item = Variable( typeof( T ), "item" );
        var text = Variable( typeof( string ), "text" );
        var concat = typeof( string ).GetMethod( nameof( string.Concat ), [typeof( object ), typeof( object )] )!;

        return Block( [text], ForEach( Constant( items ), item, Assign( text, Call( concat, text, Convert( item, typeof( object ) ) ) ) ), text );
    }

    private static Expression Count( Func<ParameterExpression, Expression> loop )
    {
        var i = Variable( typeof( int ), "i" );
        return Block( [i], loop( i ), i );
    }

    // The steps that ran, and then the value

    private static Expression Traced( Func<Func<string, Expression>, Expression> build )
    {
        var steps = Constant( new List<string>() );
        var join = typeof( ExpressionCaseTests ).GetMethod( nameof( Join ) )!;

        return BlockAsync( Call( join, steps, build( step => Call( steps, "Add", null, Constant( step ) ) ) ) );
    }

    public static string Join( List<string> steps, int value ) => string.Join( " ", [.. steps, $"{value}"] );

    public static async Task<int> LaterAsync( int value )
    {
        await Task.Yield();
        return value;
    }

    private static Expression Later( int value ) => Await( Call( typeof( ExpressionCaseTests ), nameof( LaterAsync ), null, Constant( value ) ) );
    private static Expression Later( Expression value ) => Await( Call( typeof( ExpressionCaseTests ), nameof( LaterAsync ), null, value ) );
    private static Expression Fail() => Throw( New( typeof( InvalidOperationException ) ) );
    private static Expression Name( Expression service ) => Property( service, "Name" );

    private static ParameterExpression Span() => Variable( typeof( ReadOnlySpan<char> ), "span" );
    private static Expression AssignText( Expression span, string text = "abc" ) => Assign( span, Slice( text ) );
    private static Expression Slice( string text ) => Call( typeof( MemoryExtensions ).GetMethod( "AsSpan", [typeof( string )] )!, Constant( text ) );
    private static Expression Text() => Call( Constant( "abc" ), "ToString", null );
    private static Expression At( Expression span, int index ) => At( span, Constant( index ) );
    private static Expression At( Expression span, Expression index ) => Call( typeof( ExpressionCaseTests ), nameof( CharAt ), null, span, index );

    public static char CharAt( ReadOnlySpan<char> span, int index ) => span[index];

    // The characters that an enumerable block yields, as a string

    private static Expression Items( Func<ParameterExpression, Expression[]> build )
    {
        var span = Span();
        return Call( typeof( string ), nameof( string.Concat ), [typeof( char )], BlockEnumerable( [span], build( span ) ) );
    }

    private static Expression Rounds( Func<ParameterExpression, Expression> body ) => Rounds( ( i, _ ) => body( i ) );

    private static Expression Rounds( Func<ParameterExpression, LabelTarget, Expression> body )
    {
        var i = Variable( typeof( int ), "i" );
        var (end, next) = (Label( "end" ), Label( "next" ));

        return Block( [i], Assign( i, Constant( -1 ) ), Loop( IfThenElse( LessThan( PreIncrementAssign( i ), Constant( 3 ) ), body( i, next ), Break( end ) ), end, next ) );
    }

    // A loop that uses the span, and has no yield

    private static Expression LastOf( Expression span )
    {
        var last = Variable( typeof( char ), "last" );
        return Block( [last], Rounds( i => Assign( last, At( span, i ) ) ), last );
    }

    private static IServiceProvider Services( object service = null, string key = null )
    {
        ICollection<ServiceDescriptor> services = new ServiceCollection();

        if ( service != null )
            services.Add( key == null ? new ServiceDescriptor( service.GetType(), service ) : new ServiceDescriptor( service.GetType(), key, service ) );

        return ((ServiceCollection) services).BuildServiceProvider();
    }

    public interface IService
    {
        string Name { get; }
    }

    // Says that every value is equal, null too

    public sealed class Service : IService
    {
        public string Name => "service";

        public static bool operator ==( Service left, Service right ) => true;
        public static bool operator !=( Service left, Service right ) => false;

        public override bool Equals( object obj ) => ReferenceEquals( this, obj );
        public override int GetHashCode() => 0;
    }

    public readonly struct Money( int amount )
    {
        public static implicit operator Money( int amount ) => new( amount );
        public override string ToString() => $"${amount}";
    }

    public sealed class NumberTask() : Task<int>( () => 7 )
    {
        public new static NumberTask Start()
        {
            var task = new NumberTask();
            ((Task) task).Start();
            return task;
        }
    }

    public sealed class NamedTask<TName, TValue>( TValue value ) : Task<TValue>( () => value )
    {
        public static NamedTask<TName, TValue> Start( TValue value )
        {
            var task = new NamedTask<TName, TValue>( value );
            ((Task) task).Start();
            return task;
        }
    }
}
