using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using Hyperbee.Expressions.CompilerServices;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

[TestClass]
public class ModuleBuilderProviderTests
{
    [TestMethod]
    public void DefaultModuleBuilderProvider_ShouldReturnAsyncModuleBuilder()
    {
        // Arrange
        var provider = new DefaultModuleBuilderProvider();

        // Act
        var moduleBuilder = provider.GetModuleBuilder( ModuleKind.Async );

        // Assert
        Assert.IsNotNull( moduleBuilder );
        Assert.IsInstanceOfType( moduleBuilder, typeof( ModuleBuilder ) );
    }

    [TestMethod]
    public void DefaultModuleBuilderProvider_ShouldReturnEnumerableModuleBuilder()
    {
        // Arrange
        var provider = new DefaultModuleBuilderProvider();

        // Act
        var moduleBuilder = provider.GetModuleBuilder( ModuleKind.Enumerable );

        // Assert
        Assert.IsNotNull( moduleBuilder );
        Assert.IsInstanceOfType( moduleBuilder, typeof( ModuleBuilder ) );
    }

    [TestMethod]
    [DataRow( ModuleKind.Async )]
    [DataRow( ModuleKind.Enumerable )]
    public void DefaultModuleBuilderProvider_ShouldStartNewModulesAtIntervals( ModuleKind kind )
    {
        // Arrange
        var provider = new DefaultModuleBuilderProvider();

        // Act
        var modules = GetModules( provider, kind, 3 * StateMachineModule.Capacity );

        // Assert: other tests use the same modules, so the first one here can be part full
        Assert.IsTrue( modules.Length is >= 3 and < 3 * StateMachineModule.Capacity, $"{modules.Length} modules" );
        Assert.AreEqual( modules.Length, modules.Select( module => module.Assembly.FullName ).Distinct().Count() );
    }

    [TestMethod]
    [DataRow( ModuleKind.Async )]
    [DataRow( ModuleKind.Enumerable )]
    public void CollectibleModuleBuilderProvider_ShouldStartNewModulesAtIntervals( ModuleKind kind )
    {
        // Arrange
        var provider = new CollectibleModuleBuilderProvider();

        // Act
        var modules = GetModules( provider, kind, 2 * StateMachineModule.Capacity + 1 );

        // Assert
        Assert.HasCount( 3, modules );
        Assert.AreEqual( 3, modules.Select( module => module.Assembly.FullName ).Distinct().Count() );
        Assert.IsTrue( modules.All( module => module.Assembly.IsCollectible ) );
    }

    [TestMethod]
    public void StateMachineModule_ShouldCountUses_WhenThreadsShareIt()
    {
        // Arrange
        var module = new StateMachineModule( "SharedAssembly", "SharedModule", AssemblyBuilderAccess.Run );
        var used = new System.Collections.Concurrent.ConcurrentBag<ModuleBuilder>();

        // Act
        Parallel.For( 0, 10 * StateMachineModule.Capacity, _ => used.Add( module.Get() ) );

        // Assert
        var counts = used.GroupBy( item => item ).Select( group => group.Count() ).ToArray();

        Assert.HasCount( 10, counts );
        Assert.IsTrue( counts.All( count => count == StateMachineModule.Capacity ) );
    }

    // The machine of a block can use the one of a block inside it, also when that is in another module

    [TestMethod]
    [DataRow( CompilerType.Fast, false )]
    [DataRow( CompilerType.System, false )]
    [DataRow( CompilerType.Interpret, false )]
    [DataRow( CompilerType.Hyperbee, false )]
    [DataRow( CompilerType.Fast, true )]
    [DataRow( CompilerType.System, true )]
    [DataRow( CompilerType.Interpret, true )]
    [DataRow( CompilerType.Hyperbee, true )]
    public async Task NestedBlocks_ShouldRun_WhenTheirMachinesAreInDifferentModules( CompilerType compiler, bool collectible )
    {
        // Three machines for each tree, so the end of a module falls between different ones

        var options = new ExpressionRuntimeOptions
        {
            ModuleBuilderProvider = collectible ? new CollectibleModuleBuilderProvider() : DefaultModuleBuilderProvider.Instance
        };

        for ( var index = 0; index < StateMachineModule.Capacity; index++ )
        {
            var x = Variable( typeof( int ), "x" );

            var inner = BlockAsync( new Expression[] { Assign( x, Add( x, Await( Constant( Task.FromResult( 1 ) ) ) ) ) }, options );
            var middle = BlockAsync( new Expression[] { Add( Await( inner ), x ) }, options );

            var lambda = Lambda<Func<Task<int>>>(
                BlockAsync( new[] { x }, new Expression[] { Assign( x, Constant( index ) ), Add( Await( middle ), x ) }, options ) );

            Assert.AreEqual( 3 * (index + 1), await lambda.Compile( compiler )() );
        }
    }

    private static ModuleBuilder[] GetModules( IModuleBuilderProvider provider, ModuleKind kind, int count ) =>
        [.. Enumerable.Range( 0, count ).Select( _ => provider.GetModuleBuilder( kind ) ).Distinct()];

    [TestMethod]
    public void DefaultModuleBuilderProvider_ShouldReturnDifferentInstancesForDifferentKinds()
    {
        // Arrange
        var provider = new DefaultModuleBuilderProvider();

        // Act
        var asyncModule = provider.GetModuleBuilder( ModuleKind.Async );
        var enumerableModule = provider.GetModuleBuilder( ModuleKind.Enumerable );

        // Assert
        Assert.AreNotSame( asyncModule, enumerableModule );
    }

    [TestMethod]
    public void DefaultModuleBuilderProvider_ShouldThrowOnInvalidModuleKind()
    {
        // Arrange
        var provider = new DefaultModuleBuilderProvider();

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>( () => provider.GetModuleBuilder( (ModuleKind) 999 ) );
    }

    [TestMethod]
    public void CollectibleModuleBuilderProvider_ShouldReturnAsyncModuleBuilder()
    {
        // Arrange
        var provider = new CollectibleModuleBuilderProvider();

        // Act
        var moduleBuilder = provider.GetModuleBuilder( ModuleKind.Async );

        // Assert
        Assert.IsNotNull( moduleBuilder );
        Assert.IsInstanceOfType( moduleBuilder, typeof( ModuleBuilder ) );
    }

    [TestMethod]
    public void CollectibleModuleBuilderProvider_ShouldReturnEnumerableModuleBuilder()
    {
        // Arrange
        var provider = new CollectibleModuleBuilderProvider();

        // Act
        var moduleBuilder = provider.GetModuleBuilder( ModuleKind.Enumerable );

        // Assert
        Assert.IsNotNull( moduleBuilder );
        Assert.IsInstanceOfType( moduleBuilder, typeof( ModuleBuilder ) );
    }

    [TestMethod]
    public void CollectibleModuleBuilderProvider_ShouldReturnSameInstanceOnMultipleCalls()
    {
        // Arrange
        var provider = new CollectibleModuleBuilderProvider();

        // Act
        var moduleBuilder1 = provider.GetModuleBuilder( ModuleKind.Async );
        var moduleBuilder2 = provider.GetModuleBuilder( ModuleKind.Async );

        // Assert
        Assert.AreSame( moduleBuilder1, moduleBuilder2 );
    }

    [TestMethod]
    public void CollectibleModuleBuilderProvider_ShouldReturnDifferentInstancesForDifferentKinds()
    {
        // Arrange
        var provider = new CollectibleModuleBuilderProvider();

        // Act
        var asyncModule = provider.GetModuleBuilder( ModuleKind.Async );
        var enumerableModule = provider.GetModuleBuilder( ModuleKind.Enumerable );

        // Assert
        Assert.AreNotSame( asyncModule, enumerableModule );
    }

    [TestMethod]
    public void CollectibleModuleBuilderProvider_ShouldThrowOnInvalidModuleKind()
    {
        // Arrange
        var provider = new CollectibleModuleBuilderProvider();

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>( () => provider.GetModuleBuilder( (ModuleKind) 999 ) );
    }

    [TestMethod]
    public void CollectibleModuleBuilderProvider_ShouldUseDifferentAssemblyNameThanDefault()
    {
        // Arrange
        var defaultProvider = new DefaultModuleBuilderProvider();
        var collectibleProvider = new CollectibleModuleBuilderProvider();

        // Act
        var defaultModule = defaultProvider.GetModuleBuilder( ModuleKind.Async );
        var collectibleModule = collectibleProvider.GetModuleBuilder( ModuleKind.Async );

        // Assert
        Assert.AreNotEqual( defaultModule.Assembly.FullName, collectibleModule.Assembly.FullName );
    }

    [TestMethod]
    public void CustomModuleBuilderProvider_ShouldBeUsable()
    {
        // Arrange
        var customProvider = new CustomTestModuleBuilderProvider();

        // Act
        var asyncModule = customProvider.GetModuleBuilder( ModuleKind.Async );
        var enumerableModule = customProvider.GetModuleBuilder( ModuleKind.Enumerable );

        // Assert
        Assert.IsNotNull( asyncModule );
        Assert.IsNotNull( enumerableModule );
        Assert.AreSame( asyncModule, enumerableModule ); // Custom provider uses same module for both
    }

    // Helper: Custom test provider
    private class CustomTestModuleBuilderProvider : IModuleBuilderProvider
    {
        private readonly Lazy<ModuleBuilder> _sharedModule = new( () =>
        {
            var assemblyName = new AssemblyName( "CustomTestAssembly" );
            var assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly( assemblyName, AssemblyBuilderAccess.Run );
            return assemblyBuilder.DefineDynamicModule( "CustomTestModule" );
        } );

        public ModuleBuilder GetModuleBuilder( ModuleKind kind )
        {
            return _sharedModule.Value;
        }
    }
}
