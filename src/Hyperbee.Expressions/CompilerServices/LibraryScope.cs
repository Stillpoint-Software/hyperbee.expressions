using System.Reflection;
using Hyperbee.Expressions.Internal;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// The assemblies that one module can refer to besides those that every module can.
/// </summary>
/// <remarks>
/// <para>
/// A dynamic assembly refers to another by name, and the runtime keeps the first one it finds for a
/// name. So a module that uses two copies of a library, each from a load context of its own, would use
/// the first copy for both. An assembly that can't be unloaded can't refer to one that can, either.
/// </para>
/// <para>
/// There is one scope for each load context, and one for each dynamic assembly, because those can share
/// a name within a context. The caches don't keep a library loaded.
/// </para>
/// </remarks>
internal sealed class LibraryScope
{
    // For the framework, and for what is loaded beside this library

    private static readonly LibraryScope Host = new( canUnload: false );

    private static readonly UnloadableCache<Assembly, LibraryScope> Assemblies = new();

    // The runtime keeps a context until all of it is unloaded, so a context must not keep the modules
    // of its scope. Its assemblies do that.

    private static readonly UnloadableCache<object, WeakReference<LibraryScope>> Contexts = new();

    private static readonly Assembly CoreLibrary = typeof( object ).Assembly;
    private static readonly object HostContext = AssemblyLoadContext.GetLoadContext( typeof( LibraryScope ).Assembly );

    private LibraryScope( bool canUnload ) => CanUnload = canUnload;

    /// <summary>Whether a module for this scope has to be one that can be unloaded.</summary>
    public bool CanUnload { get; }

    /// <summary>
    /// Whether this is the scope of a state machine in a module that any other can refer to, because no
    /// other assembly has its name.
    /// </summary>
    private bool IsMachine { get; init; }

    /// <summary>Whether a type can only be used from a module for its scope.</summary>
    public static bool IsNeededFor( Type type )
    {
        while ( type.HasElementType )
        {
            type = type.GetElementType()!;
        }

        if ( Of( type.Assembly ) != Host )
            return true;

        if ( !type.IsGenericType )
            return false;

        foreach ( var argument in type.GetGenericArguments() )
        {
            if ( IsNeededFor( argument ) )
                return true;
        }

        return false;
    }

    /// <summary>
    /// Adds the assemblies that a type refers to, and the scopes that they need.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <param name="inUnloadable">Whether the module that the type is for can be unloaded.</param>
    /// <param name="assemblies">The assemblies found so far.</param>
    /// <param name="scopes">The scopes found so far.</param>
    public static void Add( Type type, bool inUnloadable, HashSet<Assembly> assemblies, HashSet<LibraryScope> scopes )
    {
        while ( type.HasElementType )
        {
            type = type.GetElementType()!;
        }

        if ( type.IsGenericParameter )
            return;

        var scope = Of( type.Assembly );
        assemblies.Add( type.Assembly );

        if ( scope != Host && !(scope.IsMachine && inUnloadable) )
            scopes.Add( scope );

        if ( !type.IsGenericType )
            return;

        foreach ( var argument in type.GetGenericArguments() )
        {
            Add( argument, inUnloadable, assemblies, scopes );
        }
    }

    /// <summary>
    /// Records the scope of a state machine, so that one which refers to it can be in the same module.
    /// </summary>
    /// <param name="machine">The type of the state machine.</param>
    /// <param name="scope">The scope that its module is for, or null.</param>
    public static void SetMachine( Type machine, LibraryScope scope )
    {
        // A module that can't be unloaded is the same as one of the host's

        var assembly = machine.Assembly;
        var canUnload = assembly.IsCollectible;

        Assemblies.GetOrAdd( assembly, canUnload, _ =>
            scope ?? (canUnload ? new LibraryScope( canUnload: true ) { IsMachine = true } : Host) );
    }

    private static LibraryScope Of( Assembly assembly )
    {
        if ( ReferenceEquals( assembly, CoreLibrary ) )
            return Host;

        return Assemblies.GetOrAdd( assembly, assembly.IsCollectible, Create );
    }

    private static LibraryScope Create( Assembly assembly )
    {
        if ( assembly.IsDynamic )
            return new LibraryScope( assembly.IsCollectible );

        var context = AssemblyLoadContext.GetLoadContext( assembly );

        if ( context == null || context == HostContext || context == AssemblyLoadContext.Default )
            return Host;

        var reference = Contexts.GetOrAdd( context, assembly.IsCollectible, _ => new WeakReference<LibraryScope>( null ) );

        lock ( reference )
        {
            if ( !reference.TryGetTarget( out var scope ) )
            {
                scope = new LibraryScope( assembly.IsCollectible );
                reference.SetTarget( scope );
            }

            return scope;
        }
    }
}
