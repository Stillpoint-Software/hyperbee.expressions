using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.Internal;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// Hands out the module that a provider emits state machines into, and starts a new one at intervals.
/// </summary>
/// <remarks>
/// The runtime takes longer to create a type the more its module holds. With thousands of types in one
/// module, that takes longer than the rest of compiling a block. A module has a cost of its own, so
/// each one takes a number of types. A library in another load context gets modules of its own.
/// </remarks>
internal sealed class StateMachineModule( string assemblyName, string moduleName, AssemblyBuilderAccess access )
{
    /// <summary>
    /// How many times a module is handed out before a new one takes its place.
    /// </summary>
    internal const int Capacity = 100;

    // Counts the modules of every instance. A machine can use one in another module, and the runtime
    // finds that by name, so each assembly needs a name of its own.

    private static int __modules;

    private readonly object _lock = new();
    private readonly ConditionalWeakTable<LibraryScope, StateMachineModule> _scopes = new();
    private readonly Dictionary<string, Assembly> _assemblies = [];

    private ModuleBuilder _module;
    private int _uses;

    public ModuleBuilder Get()
    {
        lock ( _lock )
        {
            return Take();
        }
    }

    /// <summary>
    /// The module for machines that use the libraries of a scope.
    /// </summary>
    /// <param name="scope">The scope. The module lives no longer than it.</param>
    /// <param name="assemblies">The assemblies that the machine refers to.</param>
    public ModuleBuilder GetFor( LibraryScope scope, IReadOnlyCollection<Assembly> assemblies )
    {
        var module = _scopes.GetValue( scope, key => new StateMachineModule( assemblyName, moduleName, Access( key.CanUnload ) ) );

        lock ( module._lock )
        {
            // A library and its host can each have an assembly of the same name

            foreach ( var assembly in assemblies )
            {
                if ( module._assemblies.TryGetValue( assembly.GetName().Name!, out var known ) && known != assembly )
                {
                    module._module = null;
                    break;
                }
            }

            var builder = module.Take();

            foreach ( var assembly in assemblies )
            {
                module._assemblies[assembly.GetName().Name!] = assembly;
            }

            return builder;
        }
    }

    /// <summary>
    /// A module for one machine only.
    /// </summary>
    public ModuleBuilder CreateFor( bool canUnload ) => Create( Access( canUnload ) );

    private AssemblyBuilderAccess Access( bool canUnload ) => canUnload ? AssemblyBuilderAccess.RunAndCollect : access;

    private ModuleBuilder Take()
    {
        if ( _module == null || _uses == Capacity )
        {
            _module = Create( access );
            _assemblies.Clear();
            _uses = 0;
        }

        _uses++;
        return _module;
    }

    private ModuleBuilder Create( AssemblyBuilderAccess moduleAccess ) =>
        AssemblyBuilder
            .DefineDynamicAssembly(
                new AssemblyName( UniqueName( assemblyName ) ),
                typeof( StateMachineModule ).Assembly.IsCollectible ? AssemblyBuilderAccess.RunAndCollect : moduleAccess )
            .DefineDynamicModule( moduleName );

    internal static string UniqueName( string name ) => $"{name}{Interlocked.Increment( ref __modules )}";
}
