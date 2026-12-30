using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Hyperbee.Expressions;

public class InjectExpression : Expression, IDependencyInjectionExpression
{
    private readonly IServiceProvider _ownServiceProvider;
    private IServiceProvider _serviceProvider;
    private readonly Type _type;

    public InjectExpression( Type type, IServiceProvider serviceProvider, string key, Expression defaultValue )
    {
        _type = type;
        _ownServiceProvider = serviceProvider;
        _serviceProvider = serviceProvider;
        Key = key;
        DefaultValue = defaultValue;
    }

    // A provider that the tree was built with is the one to use, whatever it is compiled with

    internal bool HasOwnServiceProvider => _ownServiceProvider != null;

    public void SetServiceProvider( IServiceProvider serviceProvider )
    {
        _serviceProvider = _ownServiceProvider ?? serviceProvider;
    }

    public override ExpressionType NodeType => ExpressionType.Extension;
    public override Type Type => _type;
    public string Key { get; init; }
    public Expression DefaultValue { get; init; }
    public override bool CanReduce => true;

    // Kept, because a block is scanned several times, and each scan reduces the expression again

    private Reduced _reduced;

    private sealed record Reduced( IServiceProvider ServiceProvider, Expression Expression );

    private MethodInfo GetServiceMethodInfo => typeof( ServiceProviderServiceExtensions )
        .GetMethod( "GetService", [typeof( IServiceProvider )] )!
        .MakeGenericMethod( _type );

    private MethodInfo GetKeyedServiceMethodInfo => typeof( ServiceProviderKeyedServiceExtensions )
        .GetMethod( "GetKeyedService", [typeof( IServiceProvider ), typeof( string )] )!
        .MakeGenericMethod( _type );

    public override Expression Reduce()
    {
        if ( _serviceProvider == null )
        {
            throw new InvalidOperationException( "Service provider is not available." );
        }

        // Each compilation can set another provider

        var serviceProvider = _serviceProvider;
        var reduced = _reduced;

        if ( reduced == null || !ReferenceEquals( reduced.ServiceProvider, serviceProvider ) )
            _reduced = reduced = new Reduced( serviceProvider, Create( serviceProvider ) );

        return reduced.Expression;
    }

    private BlockExpression Create( IServiceProvider serviceProvider )
    {
        // Not of its own class, which is not public when the provider is that of a scope

        var provider = Constant( serviceProvider, typeof( IServiceProvider ) );

        // A struct is compared before it is unboxed, because it has no null to show that it is missing

        var isStruct = _type.IsValueType && Nullable.GetUnderlyingType( _type ) == null;
        var serviceValue = Variable( isStruct ? typeof( object ) : _type, "serviceValue" );

        Expression callExpression = isStruct ? GetStruct() : Key == null
            ? Call(
                null,
                GetServiceMethodInfo,
                provider
            )
            : Call(
                null,
                GetKeyedServiceMethodInfo,
                [provider, Constant( Key )]
            );

        var defaultExpression = DefaultValue ??
                                Throw( New( ExceptionHelper.ConstructorInfo, Constant( "Service is not available." ) ), _type );

        // The default can be of a type that derives from the service

        if ( defaultExpression.Type != _type )
            defaultExpression = Convert( defaultExpression, _type );

        // Not NotEqual, which would call an operator that the type defines

        var none = Constant( null, serviceValue.Type );
        var isAvailable = serviceValue.Type.IsValueType ? NotEqual( serviceValue, none ) : ReferenceNotEqual( serviceValue, none );

        return Block(
            [serviceValue],
            Assign( serviceValue, callExpression ),
            Condition(
                isAvailable,
                isStruct ? Convert( serviceValue, _type ) : serviceValue,
                defaultExpression
            )
        );

        Expression GetStruct() => Key == null
            ? Call(
                provider,
                nameof( IServiceProvider.GetService ),
                null,
                Constant( _type, typeof( Type ) )
            )
            : Call(
                Convert( provider, typeof( IKeyedServiceProvider ) ),
                nameof( IKeyedServiceProvider.GetKeyedService ),
                null,
                Constant( _type, typeof( Type ) ), Constant( Key, typeof( object ) )
            );
    }

    protected override Expression VisitChildren( ExpressionVisitor visitor )
    {
        var newDefaultValue = visitor.Visit( DefaultValue );

        return newDefaultValue == DefaultValue
            ? this
            : new InjectExpression( _type, _ownServiceProvider, Key, newDefaultValue ) { _serviceProvider = _serviceProvider };
    }
}

internal static class ExceptionHelper
{
    internal static readonly ConstructorInfo ConstructorInfo = typeof( InvalidOperationException )
        .GetConstructor( [typeof( string )] );
}

public static partial class ExpressionExtensions
{
    public static InjectExpression Inject( Type type, IServiceProvider serviceProvider, string key = null, Expression defaultValue = null )
    {
        return new InjectExpression( type, serviceProvider, key, defaultValue );
    }

    public static InjectExpression Inject( Type type, string key = null, Expression defaultValue = null )
    {
        return new InjectExpression( type, null, key, defaultValue );
    }

    public static InjectExpression Inject<T>( IServiceProvider serviceProvider, string key = null, Expression defaultValue = null )
    {
        return new InjectExpression( typeof( T ), serviceProvider, key, defaultValue );
    }

    public static InjectExpression Inject<T>( string key = null, Expression defaultValue = null )
    {
        return new InjectExpression( typeof( T ), null, key, defaultValue );
    }
}
