using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Hyperbee.Expressions.Tests.TestSupport;
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;

namespace Hyperbee.Expressions.Tests;

// This assembly stands in for a library. A load context gives a copy of it that has types and static
// fields of its own, as a host does for a plugin.

public class LibraryItem
{
    public static int Copy;

    public int Number() => Copy;

    public static int Get() => Copy;
    public static LibraryItem Make() => new();
    public static LibraryValue MakeValue() => new() { Number = Copy };
    public static Task<LibraryItem> MakeAsync() => Task.FromResult( Make() );
    public static async Task<int> GetAsync()
    {
        await Task.Yield();
        return Copy;
    }
}

public struct LibraryValue
{
    public int Number;
}

[TestClass]
public class LoadContextTests
{
    private const string Assembly = "Hyperbee.Expressions.Tests";

    private static readonly Dictionary<string, Func<Type, ExpressionRuntimeOptions, Expression>> Blocks = new()
    {
        ["async, static call"] = ( type, options ) => Result( BlockAsync( new Expression[] { Wait(), Get( type ) }, options ) ),
        ["async, await of a number"] = ( type, options ) => Result( BlockAsync( new Expression[] { Await( Call( type, "GetAsync", null ) ) }, options ) ),
        ["async, await of an item"] = ( type, options ) =>
        {
            var item = Variable( type, "item" );
            return Result( BlockAsync( new[] { item }, new Expression[] { Assign( item, Await( Call( type, "MakeAsync", null ) ) ), Number( item ) }, options ) );
        },
        ["async, variable"] = ( type, options ) =>
        {
            var item = Variable( type, "item" );
            return Result( BlockAsync( new[] { item }, new Expression[] { Assign( item, Call( type, "Make", null ) ), Wait(), Number( item ) }, options ) );
        },
        ["async, variable of a struct"] = ( type, options ) =>
        {
            var value = Variable( type.Assembly.GetType( typeof( LibraryValue ).FullName! )!, "value" );
            return Result( BlockAsync( new[] { value }, new Expression[] { Assign( value, Call( type, "MakeValue", null ) ), Wait(), Field( value, "Number" ) }, options ) );
        },
        ["async, variable of a list"] = ( type, options ) =>
        {
            var items = Variable( typeof( List<> ).MakeGenericType( type.MakeArrayType() ), "items" );
            return Result( BlockAsync( new[] { items }, new Expression[] { Assign( items, New( items.Type ) ), Wait(), Add( Property( items, "Count" ), Get( type ) ) }, options ) );
        },
        ["async, result"] = ( type, options ) => Number( Result( BlockAsync( new Expression[] { Wait(), Call( type, "Make", null ) }, options ) ) ),
        ["async, nested"] = ( type, options ) =>
        {
            var item = Variable( type, "item" );
            var inner = BlockAsync( new Expression[] { Wait(), Call( type, "Make", null ) }, options );
            return Result( BlockAsync( new[] { item }, new Expression[] { Assign( item, Await( inner ) ), Wait(), Number( item ) }, options ) );
        },
        ["async, variable of a lambda"] = ( type, options ) =>
        {
            var item = Variable( type, "item" );
            var number = Lambda<Func<int>>( Number( item ) );
            return Result( BlockAsync( new[] { item }, new Expression[] { Assign( item, Call( type, "Make", null ) ), Wait(), Invoke( number ) }, options ) );
        },
        ["enumerable, static call"] = ( type, options ) => Last( typeof( int ), BlockEnumerable( new Expression[] { YieldReturn( Get( type ) ) }, options ) ),
        ["enumerable, variable"] = ( type, options ) =>
        {
            var item = Variable( type, "item" );
            return Last( typeof( int ), BlockEnumerable( new[] { item },
                new Expression[] { Assign( item, Call( type, "Make", null ) ), YieldReturn( Constant( 0 ) ), YieldReturn( Number( item ) ) }, options ) );
        },
        ["enumerable, item"] = ( type, options ) => Number( Last( type, BlockEnumerable( new Expression[] { YieldReturn( Call( type, "Make", null ) ) }, options ) ) )
    };

    [TestMethod]
    [DynamicData( nameof( Cases ) )]
    public void Block_ShouldUseTheCopyOfItsLoadContext( string block, CompilerType compiler, bool canUnload, bool ownProvider )
    {
        var options = new ExpressionRuntimeOptions
        {
            ModuleBuilderProvider = ownProvider ? new CollectibleModuleBuilderProvider() : DefaultModuleBuilderProvider.Instance
        };

        var first = Load( 1, canUnload );
        var second = Load( 2, canUnload );

        Assert.AreEqual( 1, Run( block, first, compiler, options ) );
        Assert.AreEqual( 2, Run( block, second, compiler, options ) );
        Assert.AreEqual( 1, Run( block, first, compiler, options ) );
    }

    public static IEnumerable<object[]> Cases =>
        from block in Blocks.Keys
        from compiler in Enum.GetValues<CompilerType>()
        from canUnload in new[] { false, true }
        from ownProvider in new[] { false, true }
        select new object[] { block, compiler, canUnload, ownProvider };

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public void Block_ShouldUseTwoLibraries_WhenBothCanUnload( CompilerType compiler )
    {
        // Their assemblies have different names, so one machine can keep values of both

        var type = Load( 5, canUnload: true );
        var other = DynamicItem( "OtherLibrary", 7, AssemblyBuilderAccess.RunAndCollect );

        var item = Variable( type, "item" );
        var otherItem = Variable( other, "otherItem" );

        var block = BlockAsync(
            new[] { item, otherItem },
            Assign( item, Call( type, "Make", null ) ),
            Assign( otherItem, New( other ) ),
            Wait(),
            Add( Number( item ), Call( otherItem, "Number", null ) ) );

        Assert.AreEqual( 12, Lambda<Func<int>>( Result( block ) ).Compile( compiler )() );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public void Block_ShouldUseItsDynamicAssembly_WhenAnotherHasTheSameName( CompilerType compiler )
    {
        for ( var number = 1; number <= 3; number++ )
        {
            var type = DynamicItem( "SameName", number, number == 3 ? AssemblyBuilderAccess.RunAndCollect : AssemblyBuilderAccess.Run );
            var item = Variable( type, "item" );

            var kept = BlockAsync( new[] { item }, Assign( item, New( type ) ), Wait(), Call( item, "Number", null ) );
            var yielded = BlockEnumerable( YieldReturn( Call( New( type ), "Number", null ) ) );

            Assert.AreEqual( number, Lambda<Func<int>>( Result( kept ) ).Compile( compiler )() );
            Assert.AreEqual( number, Lambda<Func<int>>( Last( typeof( int ), yielded ) ).Compile( compiler )() );
        }
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public void Block_ShouldUseTheCopyOfTheHost_AfterOneOfAnotherContext( CompilerType compiler )
    {
        // A plugin's own copy, and then the one of the host beside something else of the plugin

        LibraryItem.Copy = 9;

        var plugin = Load( 4, canUnload: false );
        var context = AssemblyLoadContext.GetLoadContext( plugin.Assembly )!;
        var other = context.LoadFromAssemblyPath( typeof( DynamicDataAttribute ).Assembly.Location ).GetType( typeof( DynamicDataAttribute ).FullName! )!;

        Assert.AreEqual( 4, Run( "async, variable", plugin, compiler, new ExpressionRuntimeOptions() ) );

        var item = Variable( typeof( LibraryItem ), "item" );
        var unused = Variable( other, "unused" );

        var block = BlockAsync(
            new[] { item, unused },
            Assign( item, Call( typeof( LibraryItem ), "Make", null ) ),
            Assign( unused, Constant( null, other ) ),
            Wait(),
            Condition( Equal( unused, Constant( null, other ) ), Number( item ), Constant( 0 ) ) );

        Assert.AreEqual( 9, Lambda<Func<int>>( Result( block ) ).Compile( compiler )() );
    }

    [TestMethod]
    [DynamicData( nameof( Compilers ) )]
    public void Block_ShouldSayWhy_WhenItKeepsValuesOfTwoCopies( CompilerType compiler )
    {
        var first = Variable( Load( 1, canUnload: false ), "first" );
        var second = Variable( Load( 2, canUnload: false ), "second" );

        var block = BlockAsync(
            new[] { first, second },
            Assign( first, Call( first.Type, "Make", null ) ),
            Assign( second, Call( second.Type, "Make", null ) ),
            Wait(),
            Add( Number( first ), Number( second ) ) );

        var exception = Assert.Throws<NotSupportedException>( () => Lambda<Func<int>>( Result( block ) ).Compile( compiler ) );

        Assert.Contains( Assembly, exception.Message );
    }

    // Before .NET 10, a compiled call of a generic method keeps its type arguments loaded, as Task.FromResult
    // does in a lambda without a block. These blocks have such a call.

    private static IEnumerable<string> BlocksThatUnload => Environment.Version.Major >= 10
        ? Blocks.Keys
        : Blocks.Keys.Except( ["async, await of an item", "async, nested", "enumerable, item"] );

    [TestMethod]
    [DynamicData( nameof( UnloadCases ) )]
    public void Library_ShouldUnload_AfterItsBlocksRan( CompilerType compiler, bool ownProvider )
    {
        // The interpreter of .NET and FEC keep a library loaded, also when a lambda without a block uses it

        if ( compiler is CompilerType.Interpret or CompilerType.Fast )
            Assert.Inconclusive( "Suppressed: this compiler keeps the types of what it compiled." );

        var context = RunAllAndUnload( compiler, ownProvider );

        for ( var count = 0; count < 20 && context.IsAlive; count++ )
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.IsFalse( context.IsAlive );
    }

    [TestMethod]
    [DataRow( CompilerType.System )]
    [DataRow( CompilerType.Hyperbee )]
    public void Plugin_ShouldUnload_WhenItHasItsOwnCopyOfHyperbee( CompilerType compiler )
    {
        // Then what the framework keeps must not refer to anything of Hyperbee

        var context = RunPluginAndUnload( compiler );

        for ( var count = 0; count < 20 && context.IsAlive; count++ )
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.IsFalse( context.IsAlive );
    }

    [MethodImpl( MethodImplOptions.NoInlining )]
    private static WeakReference RunPluginAndUnload( CompilerType compiler )
    {
        var context = new PluginContext();

        var result = context
            .LoadFromAssemblyPath( typeof( LoadContextTests ).Assembly.Location )
            .GetType( typeof( LoadContextTests ).FullName! )!
            .GetMethod( nameof( RunAsPlugin ) )!
            .Invoke( null, [(int) compiler] );

        Assert.AreEqual( 0, result );

        context.Unload();

        return new WeakReference( context );
    }

    public static int RunAsPlugin( int compiler )
    {
        var isCopy = AssemblyLoadContext.GetLoadContext( typeof( AsyncBlockExpression ).Assembly ) != AssemblyLoadContext.Default;

        return isCopy ? BlocksThatUnload.Sum( block => Run( block, typeof( LibraryItem ), (CompilerType) compiler, new ExpressionRuntimeOptions() ) ) : -1;
    }

    private sealed class PluginContext() : AssemblyLoadContext( "plugin", isCollectible: true )
    {
        protected override System.Reflection.Assembly Load( AssemblyName name )
        {
            var path = Path.Combine( Path.GetDirectoryName( typeof( LoadContextTests ).Assembly.Location )!, $"{name.Name}.dll" );

            return name.Name!.StartsWith( "Hyperbee." ) && File.Exists( path ) ? LoadFromAssemblyPath( path ) : null;
        }
    }

    [MethodImpl( MethodImplOptions.NoInlining )]
    private static WeakReference RunAllAndUnload( CompilerType compiler, bool ownProvider )
    {
        var options = new ExpressionRuntimeOptions
        {
            ModuleBuilderProvider = ownProvider ? new CollectibleModuleBuilderProvider() : DefaultModuleBuilderProvider.Instance
        };

        var type = Load( 3, canUnload: true );

        foreach ( var block in BlocksThatUnload )
            Assert.AreEqual( 3, Run( block, type, compiler, options ) );

        var context = AssemblyLoadContext.GetLoadContext( type.Assembly )!;
        context.Unload();

        return new WeakReference( context );
    }

    public static IEnumerable<object[]> Compilers => Enum.GetValues<CompilerType>().Select( compiler => new object[] { compiler } );

    public static IEnumerable<object[]> UnloadCases =>
        from compiler in Enum.GetValues<CompilerType>()
        from ownProvider in new[] { false, true }
        select new object[] { compiler, ownProvider };

    private static int Run( string block, Type type, CompilerType compiler, ExpressionRuntimeOptions options ) =>
        Lambda<Func<int>>( Blocks[block]( type, options ) ).Compile( compiler )();

    private static Type Load( int copy, bool canUnload )
    {
        var type = new AssemblyLoadContext( $"library {copy}", canUnload )
            .LoadFromAssemblyPath( typeof( LibraryItem ).Assembly.Location )
            .GetType( typeof( LibraryItem ).FullName! )!;

        type.GetField( nameof( LibraryItem.Copy ) )!.SetValue( null, copy );

        return type;
    }

    private static Type DynamicItem( string assembly, int number, AssemblyBuilderAccess access )
    {
        var type = AssemblyBuilder.DefineDynamicAssembly( new AssemblyName( assembly ), access )
            .DefineDynamicModule( "Module" )
            .DefineType( "Item", TypeAttributes.Public );

        type.DefineDefaultConstructor( MethodAttributes.Public );

        var body = type.DefineMethod( "Number", MethodAttributes.Public, typeof( int ), Type.EmptyTypes ).GetILGenerator();
        body.Emit( OpCodes.Ldc_I4, number );
        body.Emit( OpCodes.Ret );

        return type.CreateType();
    }

    private static Expression Wait() => Await( Call( typeof( Task ), nameof( Task.Delay ), null, Constant( 1 ) ) );
    private static Expression Get( Type type ) => Call( type, "Get", null );
    private static Expression Number( Expression item ) => Call( item, "Number", null );
    private static Expression Result( Expression task ) => Property( task, "Result" );
    private static Expression Last( Type type, Expression items ) => Call( typeof( Enumerable ), nameof( Enumerable.Last ), [type], items );
}
