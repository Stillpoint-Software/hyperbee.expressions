using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Hyperbee.Expressions.Internal;

namespace Hyperbee.Expressions.CompilerServices
{
    /// <summary>
    /// Makes a module for a state machine that the runtime would not load from another one, because
    /// its layout needs a type that is not public.
    /// </summary>
    /// <remarks>
    /// The runtime checks access to a base type, and to the type of a field that holds a struct. That
    /// includes the arguments of a generic type: a machine that awaits a <c>Task</c> of a private
    /// class has a <c>ConfiguredTaskAwaiter</c> of that class in a field. An assembly can name others
    /// whose access is not checked, but only before its first type loads, so such a machine gets an
    /// assembly of its own.
    /// </remarks>
    internal static class NonPublicTypeModule
    {
        private static readonly ConstructorInfo AttributeConstructor =
            typeof( IgnoresAccessChecksToAttribute ).GetConstructor( [typeof( string )] )!;

        /// <summary>
        /// The given module, or a new one when a type of the layout is not public.
        /// </summary>
        /// <param name="module">The module that the machine would be in.</param>
        /// <param name="baseType">The base type of the machine.</param>
        /// <param name="fieldTypes">The types of its fields.</param>
        public static ModuleBuilder GetOrCreate( ModuleBuilder module, Type baseType, IEnumerable<Type> fieldTypes )
        {
            HashSet<string> assemblies = null;

            AddAssemblies( baseType, ref assemblies );

            foreach ( var fieldType in fieldTypes )
            {
                // The type of a field that holds a reference is not loaded with the machine

                if ( fieldType.IsValueType )
                    AddAssemblies( fieldType, ref assemblies );
            }

            return assemblies == null ? module : Create( module, assemblies );
        }

        private static ModuleBuilder Create( ModuleBuilder module, HashSet<string> assemblies )
        {
            var assembly = AssemblyBuilder.DefineDynamicAssembly(
                new AssemblyName( StateMachineModule.UniqueName( $"{module.Assembly.GetName().Name}.NonPublic" ) ),
                module.Assembly.IsCollectible ? AssemblyBuilderAccess.RunAndCollect : AssemblyBuilderAccess.Run );

            foreach ( var name in assemblies )
            {
                assembly.SetCustomAttribute( new CustomAttributeBuilder( AttributeConstructor, [name] ) );
            }

            return assembly.DefineDynamicModule( module.ScopeName );
        }

        private static void AddAssemblies( Type type, ref HashSet<string> assemblies )
        {
            if ( VisibilityScanner.IsVisible( type ) )
                return;

            while ( type.HasElementType )
            {
                type = type.GetElementType()!;
            }

            (assemblies ??= []).Add( type.Assembly.GetName().Name );

            foreach ( var argument in type.GetGenericArguments() )
            {
                AddAssemblies( argument, ref assemblies );
            }
        }
    }
}

namespace System.Runtime.CompilerServices
{
    // The runtime finds this attribute by its name. It has no public declaration in .NET.

    [AttributeUsage( AttributeTargets.Assembly, AllowMultiple = true )]
    internal sealed class IgnoresAccessChecksToAttribute( string assemblyName ) : Attribute
    {
        public string AssemblyName { get; } = assemblyName;
    }
}
