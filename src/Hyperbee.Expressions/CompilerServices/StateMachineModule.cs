using System.Reflection;
using System.Reflection.Emit;

namespace Hyperbee.Expressions.CompilerServices;

/// <summary>
/// Hands out the module that a provider emits state machines into, and starts a new one at intervals.
/// </summary>
/// <remarks>
/// The runtime takes longer to create a type the more its module holds. With thousands of types in one
/// module, that takes longer than the rest of compiling a block. A module has a cost of its own, so
/// each one takes a number of types.
/// </remarks>
internal sealed class StateMachineModule( string assemblyName, string moduleName, AssemblyBuilderAccess access )
{
    /// <summary>
    /// How many times a module is handed out before a new one takes its place.
    /// </summary>
    internal const int Capacity = 100;

    private readonly object _lock = new();

    private ModuleBuilder _module;
    private int _modules;
    private int _uses;

    public ModuleBuilder Get()
    {
        lock ( _lock )
        {
            if ( _module == null || _uses == Capacity )
            {
                _module = Create();
                _uses = 0;
            }

            _uses++;
            return _module;
        }
    }

    // A machine can use one in an earlier module, so each assembly needs a name of its own

    private ModuleBuilder Create()
    {
        var name = ++_modules == 1 ? assemblyName : $"{assemblyName}{_modules}";

        return AssemblyBuilder
            .DefineDynamicAssembly( new AssemblyName( name ), access )
            .DefineDynamicModule( moduleName );
    }
}
