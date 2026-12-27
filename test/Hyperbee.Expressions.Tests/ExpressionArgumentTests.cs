using System.Linq.Expressions;
using System.Text.Json;
using Hyperbee.Expressions.Lab;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;
using static Hyperbee.Expressions.Lab.ExpressionExtensions;
using LabExtensions = Hyperbee.Expressions.Lab.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// An expression that cannot work is refused when it is made.
/// </summary>
[TestClass]
public class ExpressionArgumentTests
{
    private static readonly Expression Number = Constant( 1 );
    private static readonly Expression Numbers = Constant( new[] { 1 } );
    private static readonly Expression Text = Constant( "text" );
    private static readonly ParameterExpression Variable = Expression.Variable( typeof( int ) );

    private static readonly Dictionary<string, Func<Expression>> Cases = new()
    {
        ["For, test is not a boolean"] = () => For( Empty(), Number, Empty(), Empty() ),
        ["While, test is not a boolean"] = () => While( Number, Empty() ),
        ["ForEach, not a collection"] = () => ForEach( Number, Variable, Empty() ),
        ["Map, not a collection"] = () => Map( Number, typeof( int ), item => item ),
        ["Reduce, not a collection"] = () => Reduce( Number, Number, ( sum, _ ) => sum ),
        ["Await, not awaitable"] = () => Await( Number ),
        ["YieldReturn, no value"] = () => YieldReturn( null ),
        ["BlockAsync, empty"] = () => BlockAsync( Array.Empty<Expression>() ),
        ["BlockEnumerable, empty"] = () => BlockEnumerable( Array.Empty<Expression>() ),
        ["StringFormat, format is not a string"] = () => StringFormat( Number, Number ),
        ["StringFormat, not a provider"] = () => StringFormat( Number, Text, [Number] ),
        ["Debug, condition is not a boolean"] = () => Debug( () => { }, Number, Array.Empty<Expression>() ),
        ["Fetch, url is not a string"] = () => new FetchExpression( Number, Constant( HttpMethod.Get ) ),
        ["Fetch, not a method"] = () => new FetchExpression( Text, Text ),
        ["Fetch, not headers"] = () => new FetchExpression( Text, Constant( HttpMethod.Get ), Text ),
        ["ReadJson, not a response"] = () => ReadJson( Text, typeof( int ) ),
        ["Json, unsupported input"] = () => LabExtensions.Json( Number, typeof( int ) ).Reduce(),
        ["JsonPath, not json"] = () => JsonPath( Text, Text ),
        ["Fetch, no services"] = () => new FetchExpression( Text, Constant( HttpMethod.Get ) ).Reduce(),
        ["Inject, no services"] = () => Inject<JsonDocument>().Reduce(),
        ["ConfigurationValue, no configuration"] = () => ConfigurationValue<string>( "key" ).Reduce()
    };

    public static IEnumerable<object[]> Names => Cases.Keys.Select( name => new object[] { name } );

    [TestMethod]
    [DynamicData( nameof( Names ) )]
    public void Expression_ShouldBeRefused( string name )
    {
        var error = Assert.Throws<Exception>( () => Cases[name]() );

        Assert.IsTrue( error is ArgumentException or InvalidOperationException, $"{error}" );
    }
}
