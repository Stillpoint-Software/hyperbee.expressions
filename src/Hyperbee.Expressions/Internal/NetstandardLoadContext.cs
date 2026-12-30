// Compiled only into the netstandard2.1 build, as NetstandardShims.cs is

using System.Reflection;

namespace Hyperbee.Expressions.Internal;

/// <summary>
/// Stands in for <c>AssemblyLoadContext</c>, which every runtime that this build runs on has.
/// </summary>
internal static class AssemblyLoadContext
{
    private static readonly Type ContextType = Type.GetType( "System.Runtime.Loader.AssemblyLoadContext, System.Runtime.Loader" );

    private static readonly MethodInfo GetMethod = ContextType?.GetMethod( nameof( GetLoadContext ), [typeof( Assembly )] );

    public static object Default { get; } = ContextType?.GetProperty( nameof( Default ) )?.GetValue( null );

    public static object GetLoadContext( Assembly assembly ) => GetMethod?.Invoke( null, [assembly] );
}
