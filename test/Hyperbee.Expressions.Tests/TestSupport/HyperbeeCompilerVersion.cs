using System.Diagnostics;
using Hyperbee.Expressions.Compiler;

namespace Hyperbee.Expressions.Tests.TestSupport;

public static class HyperbeeCompilerVersion
{
    private static readonly Version Current = Version.Parse(
        FileVersionInfo.GetVersionInfo( typeof( HyperbeeCompiler ).Assembly.Location ).FileVersion! );

    /// <summary>
    /// Skips a test for a bug in the Hyperbee compiler, until the tests use the version that fixes it.
    /// </summary>
    public static void SkipBefore( string version, CompilerType compiler, string bug )
    {
        if ( compiler == CompilerType.Hyperbee && Current < Version.Parse( version ) )
            Assert.Inconclusive( $"Suppressed: {bug} Fixed in Hyperbee.Expressions.Compiler {version}." );
    }
}
