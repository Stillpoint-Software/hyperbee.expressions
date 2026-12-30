using System.Reflection;
using System.Reflection.Emit;
using Hyperbee.Expressions.Internal;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// Picks the module for a state machine that has values of a library in another load context, or of a
/// dynamic assembly.
/// </summary>
internal static class LibraryModule
{
    /// <summary>
    /// The given module, or another one when the types of the layout need it.
    /// </summary>
    /// <param name="module">The module that the machine would be in.</param>
    /// <param name="provider">The provider of that module. One of the user's own decides for itself.</param>
    /// <param name="kind">The kind of the machine.</param>
    /// <param name="baseType">The base type of the machine.</param>
    /// <param name="fieldTypes">The types of its fields.</param>
    /// <param name="scope">The scope that the module is for, or null when it is the given one.</param>
    public static ModuleBuilder GetOrCreate(
        ModuleBuilder module,
        IModuleBuilderProvider provider,
        ModuleKind kind,
        Type baseType,
        IEnumerable<Type> fieldTypes,
        out LibraryScope scope )
    {
        scope = null;

        if ( provider is not IStateMachineModules modules || !IsNeeded( baseType, fieldTypes ) )
            return module;

        var inUnloadable = module.Assembly.IsCollectible;
        var assemblies = new HashSet<Assembly>();
        var scopes = new HashSet<LibraryScope>();

        LibraryScope.Add( baseType, inUnloadable, assemblies, scopes );

        foreach ( var fieldType in fieldTypes )
        {
            LibraryScope.Add( fieldType, inUnloadable, assemblies, scopes );
        }

        if ( scopes.Count == 0 )
            return module;

        ThrowIfNamesRepeat( assemblies );

        var stateMachineModule = modules.GetModule( kind );

        // One for more than one scope can't be shared, because each would keep the others loaded

        if ( scopes.Count > 1 )
            return stateMachineModule.CreateFor( scopes.Any( item => item.CanUnload ) );

        scope = scopes.First();
        return stateMachineModule.GetFor( scope, assemblies );
    }

    private static bool IsNeeded( Type baseType, IEnumerable<Type> fieldTypes )
    {
        if ( LibraryScope.IsNeededFor( baseType ) )
            return true;

        foreach ( var fieldType in fieldTypes )
        {
            if ( LibraryScope.IsNeededFor( fieldType ) )
                return true;
        }

        return false;
    }

    private static void ThrowIfNamesRepeat( HashSet<Assembly> assemblies )
    {
        var names = new HashSet<string>();

        foreach ( var assembly in assemblies )
        {
            var name = assembly.GetName().Name;

            if ( !names.Add( name ) )
            {
                throw new NotSupportedException(
                    $"A block can't keep values of two assemblies that are both named '{name}', because .NET would use the types of one for both." );
            }
        }
    }
}

/// <summary>
/// A provider that makes its modules with <see cref="StateMachineModule"/>.
/// </summary>
internal interface IStateMachineModules
{
    StateMachineModule GetModule( ModuleKind kind );
}
