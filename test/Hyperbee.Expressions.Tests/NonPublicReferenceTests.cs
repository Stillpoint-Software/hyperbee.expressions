using System.Linq.Expressions;
using System.Net;
using System.Reflection;
using System.Text.Json;
using Hyperbee.Expressions.Compiler;
using Hyperbee.Expressions.CompilerServices;
using Hyperbee.Expressions.Lab;
using Hyperbee.Expressions.Tests.TestSupport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;
using LabExtensions = Hyperbee.Expressions.Lab.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// A block can use something that is not public in a place that only shows when an expression is
/// reduced, or in a part of an expression that has no type of its own. The provider of a scope, such
/// as that of a web request, is of an internal class, for example.
/// </summary>
[TestClass]
public class NonPublicReferenceTests
{
    private const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly IServiceProvider Scoped = CreateScope();

    // Each has "one" as its value

    private static readonly Dictionary<string, Func<Expression>> Values = new()
    {
        // Constants that show when an expression is reduced

        ["Inject"] = () => Name( Inject<Tenant>( Scoped ) ),
        ["Inject, key"] = () => Name( Inject<Tenant>( Scoped, "key" ) ),
        ["Inject, default value"] = () => Name( Inject<Tenant>( Scoped, "missing", Constant( new Tenant( "one" ) ) ) ),
        ["Inject, struct"] = () => Name( Inject<TenantId>( Scoped ) ),
        ["Inject, struct and key"] = () => Name( Inject<TenantId>( Scoped, "key" ) ),
        ["Inject, private service"] = () => Name( Inject<PrivateTenant>( Scoped ) ),
        ["ConfigurationValue"] = () => ConfigurationValue<string>( new PrivateConfiguration(), "Name" ),
        ["Fetch"] = () => Reason( With( new FetchExpression( Constant( "http://localhost/" ), Constant( HttpMethod.Get ) ) ) ),
        ["Fetch, client name"] = () => Reason( With( LabExtensions.Fetch( Constant( "client" ), Constant( "http://localhost/" ) ) ) ),
        ["Json"] = () => Name( With( LabExtensions.Json( Constant( """{"name":"one"}""" ), typeof( Tenant ) ) ) ),
        ["Debug"] = () => Block( Debug( new Action<PrivateTenant>( _ => { } ), Constant( null, typeof( PrivateTenant ) ) ), Constant( "one" ) ),
        ["Custom, constant"] = () => new CustomExpression( () => Property( Convert( Constant( new PrivateTenant( "one" ) ), typeof( ITenant ) ), "Name" ) ),
        ["Custom, method"] = () => new CustomExpression( () => Call( Method( nameof( One ) ) ) ),
        ["Custom, in a custom expression"] = () => new CustomExpression( () => new CustomExpression( () => Call( Method( nameof( One ) ) ) ) ),
        ["Custom, in a loop"] = () =>
        {
            var text = Variable( typeof( string ), "text" );
            return Block( [text], ForEach( Constant( new[] { 1 } ), Variable( typeof( int ), "i" ), Assign( text, new CustomExpression( () => Call( Method( nameof( One ) ) ) ) ) ), text );
        },

        // Parts of an expression

        ["TypeIs"] = () => OneIf( TypeIs( Constant( new PrivateTenant( "one" ), typeof( object ) ), typeof( PrivateTenant ) ) ),
        ["TypeEqual"] = () => OneIf( TypeEqual( Constant( new PrivateTenant( "one" ), typeof( object ) ), typeof( PrivateTenant ) ) ),
        ["Catch"] = () => TryCatch( Throw( Constant( new PrivateException(), typeof( Exception ) ), typeof( string ) ), Catch( typeof( PrivateException ), Constant( "one" ) ) ),
        ["Switch"] = () => Switch( Constant( "a" ), Constant( "other" ), Method( nameof( AreEqual ) ), SwitchCase( Constant( "one" ), Constant( "b" ) ) ),
        ["ListInit"] = () => Property( ListInit( New( typeof( Tenants ) ), ElementInit( Method( typeof( Tenants ), "Add" ), Constant( "one" ) ) ), "Last" ),
        ["MemberInit"] = () => Property( MemberInit( New( typeof( Tenants ) ), Bind( Member( typeof( Tenants ), "_last" ), Constant( "one" ) ) ), "Last" ),
        ["MemberInit, list"] = () => Property( MemberInit( New( typeof( Tenants ) ), ListBind( Member( typeof( Tenants ), "Inner" ), ElementInit( Method( typeof( Tenants ), "Add" ), Constant( "one" ) ) ) ), "InnerLast" ),
        ["MemberInit, member"] = () => Property( MemberInit( New( typeof( Tenants ) ), MemberBind( Member( typeof( Tenants ), "Inner" ), Bind( Member( typeof( Tenants ), "_last" ), Constant( "one" ) ) ) ), "InnerLast" ),
        ["Property, private"] = () => Property( Constant( new Tenants() ), (PropertyInfo) Member( typeof( Tenants ), "Secret" ) ),
        ["Property, private setter"] = () =>
        {
            var tenants = Variable( typeof( Tenants ), "tenants" );
            return Block( [tenants], Assign( tenants, New( typeof( Tenants ) ) ), Assign( Property( tenants, "Guarded" ), Constant( "one" ) ), Property( tenants, "Guarded" ) );
        },
        ["Property, private setter in an increment"] = () =>
        {
            var tenants = Variable( typeof( Tenants ), "tenants" );
            return Block( [tenants], Assign( tenants, New( typeof( Tenants ) ) ), PreIncrementAssign( Property( tenants, "Count" ) ), OneIf( Equal( Property( tenants, "Count" ), Constant( 1 ) ) ) );
        },
        ["Property, private setter by reference"] = () =>
        {
            var tenants = Variable( typeof( Tenants ), "tenants" );
            return Block( [tenants], Assign( tenants, New( typeof( Tenants ) ) ), Call( Method( nameof( SetToOne ) ), Property( tenants, "Guarded" ) ), Property( tenants, "Guarded" ) );
        },
        ["Index, private"] = () => MakeIndex( Constant( new Tenants() ), (PropertyInfo) Member( typeof( Tenants ), "Item" ), [Constant( 0 )] )
    };

    private static readonly Dictionary<string, Func<Expression, ExpressionRuntimeOptions, Expression>> Places = new()
    {
        ["BlockAsync"] = ( value, options ) => Result( BlockAsync( new[] { Pause(), value }, options ) ),
        ["BlockAsync, no await"] = ( value, options ) => Result( BlockAsync( new[] { value }, options ) ),
        ["BlockAsync, before an await"] = ( value, options ) =>
        {
            var text = Variable( typeof( string ), "text" );
            return Result( BlockAsync( [text], new[] { Assign( text, value ), Pause(), text }, options ) );
        },
        ["BlockAsync in BlockAsync"] = ( value, options ) => Result( BlockAsync( new[] { Pause(), Await( BlockAsync( new[] { Pause(), value }, options ) ) }, options ) ),
        ["BlockEnumerable"] = ( value, options ) => First( BlockEnumerable( new Expression[] { YieldReturn( value ) }, options ) ),
        ["BlockEnumerable in BlockAsync"] = ( value, options ) => Result( BlockAsync( new[] { Pause(), First( BlockEnumerable( new Expression[] { YieldReturn( value ) }, options ) ) }, options ) )
    };

    public static IEnumerable<object[]> Data =>
        from value in Values.Keys
        from place in Places.Keys
        from compiler in new[] { CompilerType.Fast, CompilerType.System, CompilerType.Interpret, CompilerType.Hyperbee }
        from emitIntoType in new[] { false, true }
        select new object[] { value, place, compiler, emitIntoType };

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public void Block_ShouldUseWhatIsNotPublic( string value, string place, CompilerType compiler, bool emitIntoType )
    {
        if ( compiler == CompilerType.Fast && value == "Property, private setter by reference" )
            Assert.Inconclusive( "Suppressed: FEC 6.0.0 passes a null reference for a property that is passed by reference." );

        var options = new ExpressionRuntimeOptions { EmitMoveNextIntoType = emitIntoType };
        var compiled = Lambda<Func<string>>( Places[place]( Values[value](), options ) ).Compile( compiler );

        Assert.AreEqual( "one", compiled() );
        Assert.AreEqual( "one", compiled() );
    }

    public static IEnumerable<object[]> CompilerData =>
        from compiler in new[] { CompilerType.Fast, CompilerType.System, CompilerType.Interpret, CompilerType.Hyperbee }
        from emitIntoType in new[] { false, true }
        select new object[] { compiler, emitIntoType };

    [TestMethod]
    [DynamicData( nameof( CompilerData ) )]
    public void BlockAsync_ShouldShareAVariable_WhenACustomExpressionReducesToALambda( CompilerType compiler, bool emitIntoType )
    {
        // text = "other";
        // await pause;
        // set = () => text = "one"; set();
        // await pause;
        // return text;

        var text = Variable( typeof( string ), "text" );
        var set = new CustomExpression( () => Invoke( Lambda<Func<string>>( Assign( text, Constant( "one" ) ) ) ) );

        var block = BlockAsync(
            [text],
            new[] { Assign( text, Constant( "other" ) ), Pause(), set, Pause(), text },
            new ExpressionRuntimeOptions { EmitMoveNextIntoType = emitIntoType } );

        Assert.AreEqual( "one", Lambda<Func<string>>( Result( block ) ).Compile( compiler )() );
    }

    [TestMethod]
    public void BlockAsync_ShouldEmitIntoTheType_WhenOnlyPublicTypesAreNeeded()
    {
        // The provider is used as an IServiceProvider, so its class doesn't matter

        AssertHasNoDelegate( Inject<Tenant>( Scoped ) );
        AssertHasNoDelegate( Inject<Tenant>( Scoped, "key" ) );
        AssertHasNoDelegate( Inject<TenantId>( Scoped, "key" ) );
        AssertHasNoDelegate( ConfigurationValue<string>( new PrivateConfiguration(), "Name" ) );
        AssertHasNoDelegate( With( new FetchExpression( Constant( "http://localhost/" ), Constant( HttpMethod.Get ) ) ) );

        // Nothing calls the private setter

        AssertHasNoDelegate( Add( Property( Constant( new Tenants() ), "Count" ), Constant( 1 ) ) );
        AssertHasNoDelegate( Call( typeof( Math ), nameof( Math.Abs ), null, Property( Constant( new Tenants() ), "Count" ) ) );

        static void AssertHasNoDelegate( Expression value )
        {
            using var _ = CoroutineBuilderContext.SetScope( HyperbeeCoroutineDelegateBuilder.Instance );
            var machine = ((BlockExpression) BlockAsync( Pause(), value ).Reduce()).Variables[0].Type;

            Assert.IsNull( machine.GetField( "__moveNextDelegate<>" ), value.GetType().Name );
        }
    }

    private static IServiceProvider CreateScope() => new ServiceCollection()
        .AddScoped( _ => new Tenant( "one" ) )
        .AddKeyedScoped( "key", ( _, _ ) => new Tenant( "one" ) )
        .AddScoped( _ => new PrivateTenant( "one" ) )
        .Add( typeof( TenantId ), null, new TenantId( "one" ) )
        .Add( typeof( TenantId ), "key", new TenantId( "one" ) )
        .AddScoped( _ => new HttpClient( new Handler() ) )
        .AddScoped<IHttpClientFactory>( _ => new ClientFactory() )
        .AddSingleton( new JsonSerializerOptions( JsonSerializerDefaults.Web ) )
        .BuildServiceProvider()
        .CreateScope()
        .ServiceProvider;

    private static Expression With( Expression expression )
    {
        ((IDependencyInjectionExpression) expression).SetServiceProvider( Scoped );
        return expression;
    }

    private static Expression Pause() => Await( Constant( PauseAsync(), typeof( Task ) ) );
    private static async Task PauseAsync() => await Task.Delay( 1 );
    private static Expression Result( Expression task ) => Property( task, "Result" );
    private static Expression First( Expression values ) => Call( typeof( Enumerable ), nameof( Enumerable.First ), [typeof( string )], values );

    // .NET cannot read a property of a struct that comes from a try, which these can be compiled to

    private static Expression Name( Expression tenant ) => tenant.Type == typeof( TenantId )
        ? Call( Method( nameof( NameOf ) ), tenant )
        : Property( tenant, "Name" );

    public static string NameOf( TenantId id ) => id.Name;

    private static Expression Reason( Expression response ) => Property( Property( response, "Result" ), nameof( HttpResponseMessage.ReasonPhrase ) );
    private static Expression OneIf( Expression test ) => Condition( test, Constant( "one" ), Constant( "other" ) );

    private static MethodInfo Method( string name ) => Method( typeof( NonPublicReferenceTests ), name );
    private static MethodInfo Method( Type type, string name ) => type.GetMethod( name, AnyMember );
    private static MemberInfo Member( Type type, string name ) => type.GetMember( name, AnyMember ).Single();

    public static void SetToOne( ref string value ) => value = "one";
    private static string One() => "one";
    private static bool AreEqual( string left, string right ) => left != right;

    public interface ITenant
    {
        string Name { get; }
    }

    public record Tenant( string Name );

    public readonly record struct TenantId( string Name );

    private sealed class PrivateTenant( string name ) : ITenant
    {
        public string Name { get; } = name;
    }

    private sealed class PrivateException : Exception;

    public class Tenants : System.Collections.IEnumerable
    {
        private string _last;
        private Tenants _inner;

        public string Last => _last;
        public Tenants Inner => _inner ??= new Tenants();
        public string InnerLast => Inner.Last;
        public string Guarded { get; private set; }
        public int Count { get; private set; }
        private string Secret => "one";
        private string this[int index] => index == 0 ? "one" : null;

        private void Add( string name ) => _last = name;
        public System.Collections.IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    private sealed class CustomExpression( Func<Expression> reduce ) : Expression
    {
        public override ExpressionType NodeType => ExpressionType.Extension;
        public override Type Type => typeof( string );
        public override bool CanReduce => true;
        public override Expression Reduce() => reduce();
        protected override Expression VisitChildren( ExpressionVisitor visitor ) => this;
    }

    private sealed class PrivateConfiguration : IConfiguration
    {
        private readonly IConfiguration _inner = new ConfigurationBuilder().AddInMemoryCollection( [new( "Name", "one" )] ).Build();

        public string this[string key] { get => _inner[key]; set => _inner[key] = value; }
        public IEnumerable<IConfigurationSection> GetChildren() => _inner.GetChildren();
        public IChangeToken GetReloadToken() => _inner.GetReloadToken();
        public IConfigurationSection GetSection( string key ) => _inner.GetSection( key );
    }

    private sealed class Handler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken ) =>
            Task.FromResult( new HttpResponseMessage( HttpStatusCode.OK ) { ReasonPhrase = "one" } );
    }

    private sealed class ClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient( string name ) => new( new Handler() );
    }
}

file static class Services
{
    public static IServiceCollection Add( this IServiceCollection services, Type type, object key, object value )
    {
        services.Add( new ServiceDescriptor( type, key, value ) );
        return services;
    }
}
