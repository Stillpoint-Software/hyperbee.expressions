using System.Reflection;
using Hyperbee.Expressions.CompilerServices;

namespace Hyperbee.Expressions.Tests;

/// <summary>
/// An assembly that an earlier version saved to a file refers to these members by the type that declares
/// them. .NET doesn't look for a field in the base of a generic type, so moving one breaks such a file.
/// </summary>
[TestClass]
public class SavedAssemblyMembersTests
{
    private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    [TestMethod]
    [DataRow( "__state" )]
    [DataRow( "__current" )]
    [DataRow( "__disposing" )]
    public void EnumerableStateMachineBase_ShouldDeclareField( string name )
    {
        Assert.IsNotNull( typeof( EnumerableStateMachineBase<int> ).GetField( name, Declared ) );
    }

    [TestMethod]
    [DataRow( "MoveNext" )]
    [DataRow( "Clone" )]
    [DataRow( "Dispose" )]
    public void EnumerableStateMachineBase_ShouldDeclareMethod( string name )
    {
        Assert.IsNotNull( typeof( EnumerableStateMachineBase<int> ).GetMethod( name, Declared ) );
    }

    [TestMethod]
    public void AsyncTaskMethodBuilderBox_ShouldStay()
    {
        Assert.IsTrue( typeof( AsyncTaskMethodBuilderBox<int> ).IsPublic );
    }
}
