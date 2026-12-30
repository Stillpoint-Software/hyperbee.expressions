using System.Reflection.Emit;
using Hyperbee.Expressions.CompilerServices;

namespace Hyperbee.Expressions;

/// <summary>
/// Default ModuleBuilder provider using AssemblyBuilderAccess.Run.
/// </summary>
public sealed class DefaultModuleBuilderProvider : IModuleBuilderProvider
{
    public static readonly DefaultModuleBuilderProvider Instance = new();
    
    private static readonly StateMachineModule AsyncModule =
        new( "RuntimeStateMachineAssembly", "RuntimeStateMachineModule", AssemblyBuilderAccess.Run );

    private static readonly StateMachineModule EnumerableModule =
        new( "RuntimeYieldStateMachineAssembly", "RuntimeYieldStateMachineModule", AssemblyBuilderAccess.Run );

    public ModuleBuilder GetModuleBuilder( ModuleKind kind )
    {
        return kind switch
        {
            ModuleKind.Async => AsyncModule.Get(),
            ModuleKind.Enumerable => EnumerableModule.Get(),
            _ => throw new ArgumentOutOfRangeException( nameof( kind ), kind, "Unknown module kind" )
        };
    }
}
