using System.Reflection.Emit;
using Hyperbee.Expressions.CompilerServices;

namespace Hyperbee.Expressions;

/// <summary>
/// Default ModuleBuilder provider using AssemblyBuilderAccess.Run.
/// </summary>
public sealed class DefaultModuleBuilderProvider : IModuleBuilderProvider, IStateMachineModules
{
    public static readonly DefaultModuleBuilderProvider Instance = new();
    
    private static readonly StateMachineModule AsyncModule =
        new( "RuntimeStateMachineAssembly", "RuntimeStateMachineModule", AssemblyBuilderAccess.Run );

    private static readonly StateMachineModule EnumerableModule =
        new( "RuntimeYieldStateMachineAssembly", "RuntimeYieldStateMachineModule", AssemblyBuilderAccess.Run );

    public ModuleBuilder GetModuleBuilder( ModuleKind kind ) => GetModule( kind ).Get();

    StateMachineModule IStateMachineModules.GetModule( ModuleKind kind ) => GetModule( kind );

    private static StateMachineModule GetModule( ModuleKind kind )
    {
        return kind switch
        {
            ModuleKind.Async => AsyncModule,
            ModuleKind.Enumerable => EnumerableModule,
            _ => throw new ArgumentOutOfRangeException( nameof( kind ), kind, "Unknown module kind" )
        };
    }
}
