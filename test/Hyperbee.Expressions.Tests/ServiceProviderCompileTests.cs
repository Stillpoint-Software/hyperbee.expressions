using System.Linq.Expressions;
using System.Net;
using System.Text.Json;
using Hyperbee.Expressions.Compiler;
using Hyperbee.Expressions.Lab;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;
using LabExtensions = Hyperbee.Expressions.Lab.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// A tree can be compiled more than once, each time with a different service provider. Each
/// delegate uses the provider that it was compiled with.
/// </summary>
[TestClass]
public class ServiceProviderCompileTests
{
    // Each has the name of the provider as its value

    private static readonly Dictionary<string, Func<Expression>> Values = new()
    {
        ["Inject"] = () => Name( Inject<Tenant>() ),
        ["Inject, key"] = () => Name( Inject<Tenant>( "key" ) ),
        ["Inject, struct"] = () => Name( Inject<TenantId>() ),
        ["Inject, struct and key"] = () => Name( Inject<TenantId>( "key" ) ),
        ["Inject, in a default value"] = () => Name( Inject<Tenant>( "missing", Inject<Tenant>() ) ),
        ["ConfigurationValue"] = () => ConfigurationValue<string>( "Name" ),
        ["Fetch"] = () => Reason( new FetchExpression( Constant( "http://localhost/" ), Constant( HttpMethod.Get ) ) ),
        ["Fetch, client name"] = () => Reason( LabExtensions.Fetch( Constant( "client" ), Constant( "http://localhost/" ) ) ),
        ["Fetch, url"] = () => Reason( new FetchExpression( Concat( "http://localhost/", ConfigurationValue<string>( "Name" ) ), Constant( HttpMethod.Get ) ) ),
        ["Json"] = () => Name( LabExtensions.Json( Constant( Document ), typeof( Tenant ) ) ),
        ["Json from a stream"] = () => Property( BlockAsync( Name( LabExtensions.Json( DocumentStream(), typeof( Tenant ) ) ) ), "Result" ),
        ["Custom"] = () => new CustomExpression(),
        ["Custom, reduced by a visitor"] = () => new ReducedCustomExpression()
    };

    // Places for a value of type string in a tree of type string

    private static readonly Dictionary<string, Func<Expression, Expression>> Places = new()
    {
        ["Alone"] = value => value,
        ["Lambda"] = value => Invoke( Lambda<Func<string>>( value ) ),
        ["Quoted lambda"] = value => Call( Method( nameof( CompileAndRun ) ), Quote( Lambda<Func<string>>( value ) ) ),
        ["BlockAsync"] = value => Result( BlockAsync( Pause(), value ) ),
        ["BlockAsync, no await"] = value => Result( BlockAsync( value ) ),
        ["BlockAsync, before an await"] = value => WithText( text => Result( BlockAsync( Assign( text, value ), Pause(), text ) ) ),
        ["BlockAsync in BlockAsync"] = value => Result( BlockAsync( Pause(), Await( BlockAsync( Pause(), value ) ) ) ),
        ["BlockAsync, compiled apart"] = value => Result( BlockAsync( new[] { Pause(), value }, new ExpressionRuntimeOptions { EmitMoveNextIntoType = false } ) ),
        ["BlockAsync around a block that shares a variable"] = value =>
        {
            var (text, copy) = (Variable( typeof( string ), "text" ), Variable( typeof( string ), "copy" ));
            var inner = BlockAsync( [copy], Pause(), Assign( copy, text ), Pause(), copy );

            return Result( BlockAsync( [text], Pause(), Assign( text, value ), Pause(), Await( inner ) ) );
        },
        ["BlockEnumerable"] = value => First( BlockEnumerable( YieldReturn( value ) ) ),
        ["BlockEnumerable in BlockAsync"] = value => Result( BlockAsync( Pause(), First( BlockEnumerable( YieldReturn( value ) ) ) ) ),
        ["BlockAsync in BlockEnumerable"] = value => First( BlockEnumerable( YieldReturn( Result( BlockAsync( Pause(), value ) ) ) ) ),
        ["ForEach"] = value => WithText( text => ForEach( Constant( new[] { 1 } ), Variable( typeof( int ), "i" ), Assign( text, value ) ), text => text ),
        ["Using"] = value => Using( New( typeof( MemoryStream ) ), value ),
        ["StringFormat"] = value => StringFormat( Constant( "{0}" ), [Convert( value, typeof( object ) )] ),
        ["Map"] = value => First( LabExtensions.Map( Constant( new[] { 1 } ), typeof( string ), _ => value ) )
    };

    public static IEnumerable<object[]> Data =>
        from value in Values.Keys
        from place in Places.Keys
        from interpret in new[] { false, true }
        select new object[] { value, place, interpret };

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public void Compile_ShouldUseItsServiceProvider_WhenTheTreeIsCompiledAgain( string value, string place, bool interpret )
    {
        var tree = Lambda<Func<string>>( Places[place]( Values[value]() ) );

        var first = tree.Compile( Services( "one" ), interpret );
        Assert.AreEqual( "one", first() );

        var second = tree.Compile( Services( "two" ), interpret );
        var third = ((LambdaExpression) tree).Compile( Services( "three" ), interpret );

        Assert.AreEqual( "two", second() );
        Assert.AreEqual( "three", third.DynamicInvoke() );
        Assert.AreEqual( "one", first() );
    }

    [TestMethod]
    [DynamicData( nameof( Data ) )]
    public void Compile_ShouldUseItsServiceProvider_WhenNothingRunsInBetween( string value, string place, bool interpret )
    {
        var tree = Lambda<Func<string>>( Places[place]( Values[value]() ) );

        var first = tree.Compile( Services( "one" ), interpret );
        var second = tree.Compile( Services( "two" ), interpret );

        Assert.AreEqual( "one", first() );
        Assert.AreEqual( "two", second() );
    }

    public static IEnumerable<object[]> PlaceNames => Places.Keys.Select( name => new object[] { name } );

    [TestMethod]
    [DynamicData( nameof( PlaceNames ) )]
    public void Compile_ShouldUseItsServiceProvider_WhenThreadsShareTheTree( string place )
    {
        const int Threads = 6;

        for ( var round = 0; round < 8; round++ )
        {
            var tree = Lambda<Func<string>>( Places[place]( Name( Inject<Tenant>() ) ) );
            var results = new string[Threads];
            using var barrier = new Barrier( Threads );

            var threads = Enumerable.Range( 0, Threads ).Select( index => new Thread( () =>
            {
                try
                {
                    var services = Services( $"{index}" );
                    barrier.SignalAndWait();
                    results[index] = tree.Compile( services )();
                }
                catch ( Exception ex )
                {
                    results[index] = ex.ToString();
                }
            } ) ).ToArray();

            Array.ForEach( threads, thread => thread.Start() );
            Array.ForEach( threads, thread => thread.Join() );

            CollectionAssert.AreEqual( Enumerable.Range( 0, Threads ).Select( index => $"{index}" ).ToArray(), results );
        }
    }

    [TestMethod]
    [DataRow( "Alone" )]
    [DataRow( "BlockAsync" )]
    [DataRow( "BlockEnumerable" )]
    public void Compile_ShouldKeepAProviderFromTheTree( string place )
    {
        var own = Services( "own" );
        var configuration = own.GetRequiredService<IConfiguration>();

        Expression[] values =
        [
            Name( Inject<Tenant>( own ) ),
            Name( Inject( typeof( Tenant ), own, "key" ) ),
            Name( Inject<TenantId>( own ) ),
            ConfigurationValue<string>( configuration, "Name" ),
            ConfigurationValue( typeof( string ), configuration, "Name" )
        ];

        foreach ( var value in values )
        {
            var tree = Lambda<Func<string>>( Places[place]( value ) );

            Assert.AreEqual( "own", tree.Compile( Services( "one" ) )() );
            Assert.AreEqual( "own", tree.Compile( Services( "two" ) )() );
        }
    }

    [TestMethod]
    public void Compile_ShouldKeepAProviderFromTheTree_WhenTheDefaultValueUsesAnother()
    {
        // The inject has a provider, and only its default value takes the one of the compile

        var inject = Inject<Tenant>( Services( "own" ), "missing", Inject<Tenant>() );
        var tree = Lambda<Func<string>>( Name( inject ) );

        Assert.AreEqual( "one", tree.Compile( Services( "one" ) )() );
        Assert.AreEqual( "two", tree.Compile( Services( "two" ) )() );

        // A copy that a visitor makes keeps the provider too

        var found = Inject<Tenant>( Services( "own" ), null, Inject<Tenant>() );
        var copy = (InjectExpression) new DefaultReplacer().Visit( found );

        Assert.AreNotSame( found, copy );
        Assert.AreEqual( "own", Lambda<Func<string>>( Name( copy ) ).Compile( Services( "one" ) )() );
    }

    [TestMethod]
    [DataRow( false )]
    [DataRow( true )]
    public void Compile_ShouldNotUseAnEarlierProvider_WhenTheServiceIsMissing( bool interpret )
    {
        var none = new ServiceCollection().BuildServiceProvider();

        var inject = Lambda<Func<string>>( Name( Inject<Tenant>() ) );
        var withDefault = Lambda<Func<string>>( Name( Inject<Tenant>( null, Constant( new Tenant( "default" ) ) ) ) );
        var configuration = Lambda<Func<string>>( ConfigurationValue<string>( "Name" ) );

        Assert.AreEqual( "one", inject.Compile( Services( "one" ), interpret )() );
        Assert.AreEqual( "one", withDefault.Compile( Services( "one" ), interpret )() );
        Assert.AreEqual( "one", configuration.Compile( Services( "one" ), interpret )() );

        Assert.ThrowsExactly<InvalidOperationException>( () => inject.Compile( none, interpret )() );
        Assert.AreEqual( "default", withDefault.Compile( none, interpret )() );
        Assert.ThrowsExactly<InvalidOperationException>( () => configuration.Compile( none, interpret ) );
    }

    private static readonly Dictionary<string, IExpressionCompiler> Compilers = new()
    {
        ["System"] = SystemExpressionCompiler.Instance,
        ["Hyperbee"] = HyperbeeExpressionCompiler.Instance
    };

    public static IEnumerable<object[]> CompilerData =>
        from value in Values.Keys
        from place in Places.Keys
        from compiler in Compilers.Keys
        select new object[] { value, place, compiler };

    [TestMethod]
    [DynamicData( nameof( CompilerData ) )]
    public void Compile_ShouldUseItsServiceProvider_WhenACompilerIsGiven( string value, string place, string compiler )
    {
        var tree = Lambda<Func<string>>( Places[place]( Values[value]() ) );

        var first = tree.Compile( Services( "one" ), Compilers[compiler] );
        var second = (Func<string>) ((LambdaExpression) tree).Compile( Services( "two" ), Compilers[compiler] );

        Assert.AreEqual( "one", first() );
        Assert.AreEqual( "two", second() );
        Assert.AreEqual( "one", first() );
    }

    [TestMethod]
    public void Compile_ShouldUseTheGivenCompiler()
    {
        var tree = Lambda<Func<string>>( Name( Inject<Tenant>() ) );
        var compiler = new RecordingCompiler();

        Assert.AreEqual( "one", tree.Compile( Services( "one" ), compiler )() );
        Assert.AreEqual( "two", ((Func<string>) ((LambdaExpression) tree).Compile( Services( "two" ), compiler ))() );
        Assert.AreEqual( "generic, plain", string.Join( ", ", compiler.Calls ) );
    }

    [TestMethod]
    public void Compile_ShouldThrow_WhenTheProviderOrTheCompilerIsNull()
    {
        var tree = Lambda<Func<string>>( Constant( "" ) );
        var (services, compiler) = (Services( "one" ), SystemExpressionCompiler.Instance);

        Assert.AreEqual( "serviceProvider", Assert.ThrowsExactly<ArgumentNullException>( () => tree.Compile( null, compiler ) ).ParamName );
        Assert.AreEqual( "compiler", Assert.ThrowsExactly<ArgumentNullException>( () => tree.Compile( services, null ) ).ParamName );
        Assert.AreEqual( "serviceProvider", Assert.ThrowsExactly<ArgumentNullException>( () => ((LambdaExpression) tree).Compile( null, compiler ) ).ParamName );
        Assert.AreEqual( "compiler", Assert.ThrowsExactly<ArgumentNullException>( () => ((LambdaExpression) tree).Compile( services, null ) ).ParamName );
    }

    [TestMethod]
    public void Compile_ShouldLeaveTheTreeAsItWas()
    {
        var (inject, configuration) = (Inject<Tenant>(), ConfigurationValue<string>( "Name" ));
        var custom = new CustomExpression();
        var tree = Lambda<Func<string>>( Concat( Concat( Name( inject ), configuration ), custom ) );

        Assert.AreEqual( "oneoneone", tree.Compile( Services( "one" ) )() );

        Assert.ThrowsExactly<InvalidOperationException>( () => inject.Reduce() );
        Assert.ThrowsExactly<InvalidOperationException>( () => configuration.Reduce() );
        Assert.IsNull( custom.Provider );
    }

    [TestMethod]
    public void Compile_ShouldReduceABlockOnce_WhenItIsUsedTwice()
    {
        var reduced = 0;
        var block = BlockAsync( Pause(), Concat( Name( Inject<Tenant>() ), new CountedExpression( () => reduced++ ) ) );
        var once = Lambda<Func<string>>( Result( block ) );
        var twice = Lambda<Func<string>>( Concat( Result( block ), Result( block ) ) );

        Assert.AreEqual( "one", once.Compile( Services( "one" ) )() );
        var expected = reduced;

        reduced = 0;
        Assert.AreEqual( "twotwo", twice.Compile( Services( "two" ) )() );
        Assert.AreEqual( expected, reduced );
    }

    [TestMethod]
    public void Compile_ShouldNotReduceABlockAgain_WhenTheProviderIsTheSame()
    {
        var reduced = 0;
        var tree = Lambda<Func<string>>( Result( BlockAsync( Pause(), Concat( Name( Inject<Tenant>() ), new CountedExpression( () => reduced++ ) ) ) ) );
        var (one, two) = (Services( "one" ), Services( "two" ));

        Assert.AreEqual( "one", tree.Compile( one )() );
        Assert.AreNotEqual( 0, reduced );

        reduced = 0;
        Assert.AreEqual( "one", tree.Compile( one )() );
        Assert.AreEqual( 0, reduced );

        Assert.AreEqual( "two", tree.Compile( two )() );
        Assert.AreEqual( "one", tree.Compile( one )() );
    }

    [TestMethod]
    public void SetServiceProvider_ShouldUseTheLastProvider()
    {
        var expression = Name( Inject<Tenant>() );
        var configuration = ConfigurationValue<string>( "Name" );
        var inject = (IDependencyInjectionExpression) ((MemberExpression) expression).Expression!;

        foreach ( var name in new[] { "one", "two" } )
        {
            inject.SetServiceProvider( Services( name ) );
            configuration.SetServiceProvider( Services( name ) );

            Assert.AreEqual( name, Lambda<Func<string>>( expression ).Compile()() );
            Assert.AreEqual( name, Lambda<Func<string>>( configuration ).Compile()() );
        }
    }

    // Parts of the trees

    private const string Document = """{"one":"one","two":"two","three":"three"}""";

    public sealed record Tenant( string Name );

    public readonly record struct TenantId( string Name );

    public static string CompileAndRun( Expression<Func<string>> lambda ) => lambda.Compile()();

    private static System.Reflection.MethodInfo Method( string name ) => typeof( ServiceProviderCompileTests ).GetMethod( name )!;

    public static string NameOf( TenantId id ) => id.Name;

    // .NET cannot read a property of a struct that comes from a try, which these can be compiled to

    private static Expression Name( Expression value ) => value.Type == typeof( TenantId )
        ? Call( Method( nameof( NameOf ) ), value )
        : Property( value, "Name" );

    private static Expression Result( Expression task ) => Property( task, "Result" );

    private static Expression Reason( Expression response ) => Property( Result( response ), nameof( HttpResponseMessage.ReasonPhrase ) );

    private static Expression First( Expression items ) => Call( typeof( Enumerable ), nameof( Enumerable.First ), [typeof( string )], items );

    private static Expression Pause() => Await( Call( typeof( Task ), nameof( Task.Delay ), null, Constant( 1 ) ) );

    private static Expression Concat( object left, Expression right ) => Call(
        typeof( string ).GetMethod( nameof( string.Concat ), [typeof( string ), typeof( string )] )!,
        left as Expression ?? Constant( left ), right );

    private static Expression WithText( params Func<ParameterExpression, Expression>[] body )
    {
        var text = Variable( typeof( string ), "text" );
        return Block( [text], body.Select( part => part( text ) ) );
    }

    private static Expression DocumentStream() => Convert(
        New( typeof( MemoryStream ).GetConstructor( [typeof( byte[] )] )!, Constant( System.Text.Encoding.UTF8.GetBytes( Document ) ) ),
        typeof( Stream ) );

    private static ServiceProvider Services( string name )
    {
        var services = new ServiceCollection();

        services.AddSingleton( new Tenant( name ) );
        services.AddKeyedSingleton( "key", new Tenant( name ) );
        ((ICollection<ServiceDescriptor>) services).Add( new ServiceDescriptor( typeof( TenantId ), new TenantId( name ) ) );
        ((ICollection<ServiceDescriptor>) services).Add( new ServiceDescriptor( typeof( TenantId ), "key", new TenantId( name ) ) );
        services.AddSingleton<IConfiguration>( new ConfigurationBuilder()
            .AddInMemoryCollection( new Dictionary<string, string> { ["Name"] = name } )
            .Build() );
        services.AddSingleton( new JsonSerializerOptions { PropertyNamingPolicy = new NameIs( name ) } );
        services.AddSingleton( _ => new HttpClient( new Handler( name ) ) );
        services.AddHttpClient( "client" ).ConfigurePrimaryHttpMessageHandler( () => new Handler( name ) );

        return services.BuildServiceProvider();
    }

    private sealed class RecordingCompiler : IExpressionCompiler
    {
        public List<string> Calls { get; } = [];

        public Delegate Compile( LambdaExpression lambda )
        {
            Calls.Add( "plain" );
            return lambda.Compile();
        }

        public TDelegate Compile<TDelegate>( Expression<TDelegate> lambda ) where TDelegate : Delegate
        {
            Calls.Add( "generic" );
            return lambda.Compile();
        }

        public Delegate TryCompile( LambdaExpression lambda ) => throw new NotSupportedException();

        public TDelegate TryCompile<TDelegate>( Expression<TDelegate> lambda ) where TDelegate : Delegate => throw new NotSupportedException();
    }

    private sealed class NameIs( string name ) : JsonNamingPolicy
    {
        public override string ConvertName( string _ ) => name;
    }

    private sealed class Handler( string name ) : HttpMessageHandler
    {
        // A path other than the name of the provider comes from the wrong one

        protected override Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
        {
            var path = request.RequestUri!.AbsolutePath.Trim( '/' );

            return Task.FromResult( new HttpResponseMessage( HttpStatusCode.OK )
            {
                ReasonPhrase = path == "" || path == name ? name : $"{name} with {path}"
            } );
        }
    }

    private sealed class DefaultReplacer : ExpressionVisitor
    {
        protected override Expression VisitExtension( Expression node ) =>
            node is InjectExpression { DefaultValue: null }
                ? Constant( new Tenant( "default" ) )
                : base.VisitExtension( node );
    }

    // As the documentation shows how to write one

    private sealed class CustomExpression : Expression, IDependencyInjectionExpression
    {
        public IServiceProvider Provider { get; private set; }

        public override ExpressionType NodeType => ExpressionType.Extension;
        public override Type Type => typeof( string );
        public override bool CanReduce => true;

        public void SetServiceProvider( IServiceProvider serviceProvider ) => Provider = serviceProvider;
        public override Expression Reduce() => Constant( Provider.GetRequiredService<Tenant>().Name );
        protected override Expression VisitChildren( ExpressionVisitor visitor ) => this;
    }

    private sealed class ReducedCustomExpression : Expression, IDependencyInjectionExpression
    {
        private IServiceProvider _provider;

        public override ExpressionType NodeType => ExpressionType.Extension;
        public override Type Type => typeof( string );
        public override bool CanReduce => true;

        public void SetServiceProvider( IServiceProvider serviceProvider ) => _provider = serviceProvider;
        public override Expression Reduce() => Constant( _provider.GetRequiredService<Tenant>().Name );
    }

    private sealed class CountedExpression( Action reduced ) : Expression
    {
        public override ExpressionType NodeType => ExpressionType.Extension;
        public override Type Type => typeof( string );
        public override bool CanReduce => true;

        public override Expression Reduce()
        {
            reduced();
            return Constant( "" );
        }

        protected override Expression VisitChildren( ExpressionVisitor visitor ) => this;
    }
}
