using System.Linq.Expressions;
using System.Net;
using System.Text.Json;
using Hyperbee.Expressions.Lab;
using Hyperbee.Expressions.Tests.TestSupport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;
using static Hyperbee.Expressions.Lab.ExpressionExtensions;
using LabExtensions = Hyperbee.Expressions.Lab.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// A visitor that changes one part of an expression makes a new one from the parts. The copy has
/// to do what the original does.
/// </summary>
[TestClass]
public class ExpressionCopyTests
{
    private static readonly Dictionary<string, Func<Expression>> Cases = new()
    {
        ["For"] = () => Sum( ( i, s ) => For( [i], Assign( i, Constant( 0 ) ), LessThan( i, Constant( 4 ) ), PostIncrementAssign( i ), AddAssign( s, i ) ) ),
        ["For, break and continue"] = () => Sum( ( i, s ) => For( [i], Assign( i, Constant( 0 ) ), LessThan( i, Constant( 9 ) ), PostIncrementAssign( i ), Jumps( i, s ) ) ),
        ["ForEach"] = () => Sum( ( i, s ) => ForEach( Numbers, i, AddAssign( s, i ) ) ),
        ["ForEach, break and continue"] = () => Sum( ( i, s ) => ForEach( Numbers, i, Jumps( i, s ) ) ),
        ["While"] = () => Sum( ( i, s ) => Block( [i], Assign( i, Constant( 0 ) ), While( LessThan( PreIncrementAssign( i ), Constant( 4 ) ), AddAssign( s, i ) ) ) ),
        ["While, break and continue"] = () => Sum( ( i, s ) => Block( [i], Assign( i, Constant( 0 ) ), While( LessThan( PreIncrementAssign( i ), Constant( 9 ) ), Jumps( i, s ) ) ) ),
        ["Using"] = () =>
        {
            var stream = Variable( typeof( MemoryStream ), "stream" );
            return Using( stream, New( typeof( MemoryStream ).GetConstructor( [typeof( int )] )!, Constant( 7 ) ), Property( stream, nameof( MemoryStream.Capacity ) ) );
        },
        ["Using, no variable"] = () => Using( New( typeof( MemoryStream ).GetConstructor( [typeof( int )] )!, Constant( 7 ) ), Constant( 3 ) ),
        ["Map"] = () => Joined( Map( Numbers, x => Add( x, Constant( 1 ) ) ) ),
        ["Map, index"] = () => Joined( Map( Numbers, ( x, i ) => Add( x, Multiply( i, Constant( 10 ) ) ) ) ),
        ["Map, index and source"] = () => Joined( Map( Numbers, ( x, i, source ) => Add( x, Add( i, ArrayLength( source ) ) ) ) ),
        ["Map, result type"] = () => Joined( Map( Numbers, typeof( string ), x => Call( Add( x, Constant( 1 ) ), "ToString", null ) ) ),
        ["Reduce"] = () => Reduce( Numbers, Constant( 5 ), ( sum, x ) => Add( sum, Add( x, Constant( 1 ) ) ) ),
        ["Reduce, index"] = () => Reduce( Numbers, Constant( 5 ), ( sum, x, i ) => Add( sum, Multiply( x, Add( i, Constant( 1 ) ) ) ) ),
        ["Reduce, index and source"] = () => Reduce( Numbers, Constant( 5 ), ( sum, x, i, source ) => Add( sum, Multiply( x, Add( i, ArrayLength( source ) ) ) ) ),
        ["StringFormat"] = () => StringFormat( Constant( "{0} {1}" ), [Constant( 1 ), Constant( 2 )] ),
        ["Debug"] = () => Sum( ( _, s ) => Block( Debug( ( int value ) => { }, Constant( true ), Constant( 1 ) ), AddAssign( s, Constant( 2 ) ) ) ),
        ["Await"] = () => Result( BlockAsync( Await( Call( typeof( Task ), nameof( Task.FromResult ), [typeof( int )], Constant( 4 ) ) ) ) ),
        ["BlockAsync, variable"] = () =>
        {
            var x = Variable( typeof( int ), "x" );
            return Result( BlockAsync( [x], Assign( x, Constant( 4 ) ), Pause(), x ) );
        },
        ["BlockEnumerable, variable"] = () =>
        {
            var x = Variable( typeof( int ), "x" );
            return Joined( BlockEnumerable( [x], Assign( x, Constant( 4 ) ), YieldReturn( x ), YieldReturn( Constant( 5 ) ), YieldBreak(), YieldReturn( x ) ) );
        },
        ["ForEach that waits"] = () => Result( BlockAsync( Sum( ( i, s ) => ForEach( Numbers, i, Block( Pause(), AddAssign( s, i ) ) ) ) ) ),
        ["Map that waits"] = () => Result( BlockAsync( Joined( Map( Numbers, x => Block( Pause(), Add( x, Constant( 1 ) ) ) ) ) ) ),
        ["Reduce that waits"] = () => Result( BlockAsync( Reduce( Numbers, Constant( 5 ), ( sum, x, i ) => Block( Pause(), Add( sum, Add( x, i ) ) ) ) ) ),
        ["ForEach over a block"] = () => Sum( ( i, s ) => ForEach( TwoAndThree(), i, AddAssign( s, i ) ) ),
        ["Map over a block"] = () => Joined( Map( TwoAndThree(), x => Add( x, Constant( 1 ) ) ) ),
        ["For, labels"] = () => Sum( ( i, s ) =>
        {
            var (end, next) = (Label(), Label());
            return For( [i], Assign( i, Constant( 0 ) ), LessThan( i, Constant( 9 ) ), PostIncrementAssign( i ), Jumps( i, s )( end, next ), end, next );
        } ),
        ["While, labels"] = () => Sum( ( i, s ) =>
        {
            var (end, next) = (Label(), Label());
            return Block( [i], Assign( i, Constant( 0 ) ), While( LessThan( PreIncrementAssign( i ), Constant( 9 ) ), Jumps( i, s )( end, next ), end, next ) );
        } ),
        ["StringFormat, provider"] = () => StringFormat( Constant( new System.Globalization.CultureInfo( "de-DE" ) ), Constant( "{0}" ), [Constant( 1.5 )] ),
        ["Json from a stream"] = () => Property( Result( BlockAsync( LabExtensions.Json( JsonStream(), typeof( Named ) ) ) ), "Name" ),
        ["Json from a stream, with a wait before"] = () => Property( Result( BlockAsync( Pause(), LabExtensions.Json( JsonStream(), typeof( Named ) ) ) ), "Name" ),
        ["ReadBytes"] = () => ArrayLength( Result( BlockAsync( Await( ReadBytes( Provided( new FetchExpression( Constant( "http://localhost/a" ), Constant( HttpMethod.Get ) ) ) ) ) ) ) ),
        ["ConfigurationValue"] = () => ConfigurationValue<string>( Configuration, "Name" ),
        ["Inject"] = () => Call( Inject<Uri>( Services ), "ToString", null ),
        ["Inject, default value"] = () => WithText( text => Inject<string>( Services, null, text ) ),
        ["Json"] = () => Property( LabExtensions.Json( Constant( "{\"Name\":\"value\"}" ), typeof( Named ) ), "Name" ),
        ["Json, options"] = () => Property( Provided( LabExtensions.Json( Constant( "{\"NAME\":\"value\"}" ), typeof( Named ) ) ), "Name" ),
        ["JsonPath"] = () => Call( typeof( Enumerable ), "Count", [typeof( JsonElement )], JsonPath( LabExtensions.Json( Constant( "[1,2]" ) ), Constant( "$[*]" ) ) ),
        ["Fetch"] = () => Status( Provided( new FetchExpression( Constant( "http://localhost/a" ), Constant( HttpMethod.Get ) ) ) ),
        ["Fetch, client name"] = () => Status( Provided( Fetch( Constant( "client" ), Constant( "http://localhost/a" ) ) ) )
    };

    public static IEnumerable<object[]> Names => Cases.Keys.Select( name => new object[] { name } );

    public static IEnumerable<object[]> Data =>
        from name in Cases.Keys
        from compiler in Enum.GetValues<CompilerType>()
        select new object[] { name, compiler };

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public void Copy_ShouldDoTheSame_WhenConstantsAreReplaced( string name, CompilerType compiler )
    {
        Assert.AreEqual( Run( Cases[name](), compiler ), Run( new ConstantCopier().Visit( Cases[name]() ), compiler ) );
    }

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public void Copy_ShouldDoTheSame_WhenVariablesAreRenamed( string name, CompilerType compiler )
    {
        Assert.AreEqual( Run( Cases[name](), compiler ), Run( new VariableRenamer().Visit( Cases[name]() ), compiler ) );
    }

    [TestMethod]
    [DynamicData( nameof( Names ) )]
    public void Visit_ShouldReturnTheSameExpression_WhenNothingChanges( string name )
    {
        var expression = Cases[name]();

        Assert.AreSame( expression, new Unchanged().Visit( expression ) );
    }

    private static string Run( Expression expression, CompilerType compiler ) =>
        $"{Lambda<Func<object>>( Convert( expression, typeof( object ) ) ).Compile( compiler )()}";

    private sealed class ConstantCopier : ExpressionVisitor
    {
        protected override Expression VisitConstant( ConstantExpression node ) => Constant( node.Value, node.Type );
    }

    private sealed class VariableRenamer : ExpressionVisitor
    {
        private readonly Dictionary<ParameterExpression, ParameterExpression> _renamed = [];

        protected override Expression VisitParameter( ParameterExpression node )
        {
            if ( !_renamed.TryGetValue( node, out var renamed ) )
                _renamed[node] = renamed = Variable( node.Type, $"{node.Name}Renamed" );

            return renamed;
        }
    }

    // DebugExpression and StringFormatExpression are visited as what they reduce to

    private sealed class Unchanged : ExpressionVisitor
    {
        protected override Expression VisitExtension( Expression node ) =>
            node is DebugExpression or StringFormatExpression ? node : base.VisitExtension( node );
    }

    // Parts of the trees

    public sealed record Named( string Name );

    private static readonly IConfiguration Configuration = new ConfigurationBuilder()
        .AddInMemoryCollection( new Dictionary<string, string> { ["Name"] = "value" } )
        .Build();

    private static readonly IServiceProvider Services = CreateServices();

    private static ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();

        services.AddSingleton( new Uri( "http://localhost/" ) );
        services.AddSingleton( new JsonSerializerOptions { PropertyNameCaseInsensitive = true } );
        services.AddSingleton( _ => new HttpClient( new Handler( HttpStatusCode.OK ) ) );
        services.AddHttpClient( "client" ).ConfigurePrimaryHttpMessageHandler( () => new Handler( HttpStatusCode.Accepted ) );

        return services.BuildServiceProvider();
    }

    private sealed class Handler( HttpStatusCode status ) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken ) =>
            Task.FromResult( new HttpResponseMessage( status ) );
    }

    private static T Provided<T>( T expression ) where T : Expression, IDependencyInjectionExpression
    {
        expression.SetServiceProvider( Services );
        return expression;
    }

    private static Expression WithText( Func<ParameterExpression, Expression> body )
    {
        var text = Variable( typeof( string ), "text" );
        return Block( [text], Assign( text, Constant( "text" ) ), body( text ) );
    }

    private static Expression TwoAndThree() => BlockEnumerable( YieldReturn( Constant( 2 ) ), YieldReturn( Constant( 3 ) ) );

    private static Expression JsonStream() => Convert(
        New( typeof( MemoryStream ).GetConstructor( [typeof( byte[] )] )!, Constant( "{\"Name\":\"value\"}"u8.ToArray() ) ),
        typeof( Stream ) );

    private static Expression Numbers => Constant( new[] { 1, 2, 3, 4 } );

    private static Expression Pause() => Await( Call( typeof( Task ), nameof( Task.Delay ), null, Constant( 1 ) ) );

    private static Expression Result( Expression task ) => Property( task, "Result" );

    private static Expression Status( Expression response ) => Property( Result( response ), nameof( HttpResponseMessage.StatusCode ) );

    private static Expression Joined( Expression items ) =>
        Call( typeof( string ), nameof( string.Join ), [items.Type.IsArray ? items.Type.GetElementType()! : items.Type.GetGenericArguments()[0]], Constant( "," ), items );

    private static Expression Sum( Func<ParameterExpression, ParameterExpression, Expression> loop )
    {
        var (i, s) = (Variable( typeof( int ), "i" ), Variable( typeof( int ), "s" ));
        return Block( [s], Assign( s, Constant( 0 ) ), loop( i, s ), s );
    }

    private static LoopBody Jumps( ParameterExpression i, ParameterExpression s ) => ( breakLabel, continueLabel ) => Block(
        IfThen( Equal( i, Constant( 1 ) ), Continue( continueLabel ) ),
        IfThen( Equal( i, Constant( 4 ) ), Break( breakLabel ) ),
        AddAssign( s, i ) );
}
