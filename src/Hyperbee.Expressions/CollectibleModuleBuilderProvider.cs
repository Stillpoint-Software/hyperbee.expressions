using System.Reflection.Emit;
using Hyperbee.Expressions.CompilerServices;

namespace Hyperbee.Expressions;

/// <summary>
/// A <see cref="IModuleBuilderProvider"/> whose generated types can be unloaded, scoped to
/// the lifetime of the provider instance.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="DefaultModuleBuilderProvider"/> emits into assemblies that can't be unloaded, so every
/// state machine type ever built stays loaded. That suits an application that compiles a fixed set
/// of expressions at startup. It does not suit a host that compiles expressions in response to
/// input -- a scripting engine, a rules engine, a request-scoped pipeline -- where types
/// accumulate without bound.
/// </para>
/// <para>
/// This provider creates collectible assemblies of its own. Each unloads once nothing references
/// the provider, the types in it, or any instance or delegate of those types. Hold the
/// provider for as long as the compiled delegates are in use; drop both together to reclaim.
/// Collection is not immediate -- the runtime unloads when the last reference is collected.
/// </para>
/// <example>
/// <code>
/// var provider = new CollectibleModuleBuilderProvider();
/// var options = new ExpressionRuntimeOptions { ModuleBuilderProvider = provider };
/// var compiled = Lambda&lt;Func&lt;Task&lt;int&gt;&gt;&gt;( BlockAsync( ..., options ) ).Compile();
/// </code>
/// </example>
/// </remarks>
public sealed class CollectibleModuleBuilderProvider : IModuleBuilderProvider, IStateMachineModules
{
    // Distinct names keep the assemblies apart in a diagnostic dump, the way the
    // process-wide provider names its own.

    private readonly StateMachineModule _asyncModule =
        new( "CollectibleStateMachineAssembly", "CollectibleStateMachineModule", AssemblyBuilderAccess.RunAndCollect );

    private readonly StateMachineModule _enumerableModule =
        new( "CollectibleYieldStateMachineAssembly", "CollectibleYieldStateMachineModule", AssemblyBuilderAccess.RunAndCollect );

    public ModuleBuilder GetModuleBuilder( ModuleKind kind ) => GetModule( kind ).Get();

    StateMachineModule IStateMachineModules.GetModule( ModuleKind kind ) => GetModule( kind );

    private StateMachineModule GetModule( ModuleKind kind )
    {
        return kind switch
        {
            ModuleKind.Async => _asyncModule,
            ModuleKind.Enumerable => _enumerableModule,
            _ => throw new ArgumentOutOfRangeException( nameof( kind ), kind, "Unknown module kind" )
        };
    }
}
