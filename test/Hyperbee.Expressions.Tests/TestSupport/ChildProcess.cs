using System.Diagnostics;

namespace Hyperbee.Expressions.Tests.TestSupport;

/// <summary>
/// Runs part of a test in a process of its own, for a failure that ends the process.
/// </summary>
/// <remarks>
/// A stack overflow can't be caught. In the test host it would end the whole run, and say nothing
/// about the test that caused it.
/// </remarks>
internal static class ChildProcess
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes( 2 );

    private static readonly Dictionary<string, Action<string[]>> Commands = new()
    {
        [nameof( DeepTreeTests )] = DeepTreeTests.RunInChild
    };

    /// <summary>Runs a command of this assembly, and fails the test when it does not succeed.</summary>
    public static void Run( string command, params string[] arguments )
    {
        // The test host may not be dotnet itself, but it runs on the runtime of one

        var runtime = Path.GetDirectoryName( typeof( object ).Assembly.Location )!;
        var dotnet = Path.GetFullPath( Path.Combine( runtime, "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet" ) );

        var start = new ProcessStartInfo( dotnet ) { RedirectStandardOutput = true, RedirectStandardError = true };

        foreach ( var argument in (string[]) [typeof( ChildProcess ).Assembly.Location, command, .. arguments] )
            start.ArgumentList.Add( argument );

        using var process = Process.Start( start )!;

        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();

        if ( !process.WaitForExit( Timeout ) )
        {
            process.Kill();
            Assert.Fail( $"No result after {Timeout}. {output.Result}" );
        }

        if ( process.ExitCode != 0 )
            Assert.Fail( $"Exit code {process.ExitCode:x}. {output.Result}{Environment.NewLine}{Shorten( error.Result )}" );

        static string Shorten( string text ) => text.Length < 4000 ? text : text[..4000];
    }

    public static int Main( string[] arguments )
    {
        if ( arguments.Length == 0 || !Commands.TryGetValue( arguments[0], out var command ) )
        {
            Console.Error.WriteLine( "Use dotnet test to run the tests." );
            return 2;
        }

        command( arguments[1..] );
        return 0;
    }
}
