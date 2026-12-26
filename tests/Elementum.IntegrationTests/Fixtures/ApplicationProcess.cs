using System.Diagnostics;
using System.Reflection;

namespace Elementum.IntegrationTests.Fixtures;

/// <summary>
/// Runs the API or the Worker in its own process, like in production. So tests can check its exit code and its log.
/// </summary>
internal static class ApplicationProcess
{
    /// <summary>An application that does not end must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    /// <summary>Starts the application and waits for its end.</summary>
    /// <returns>The exit code and everything that the application has written to the console.</returns>
    public static async Task<(int ExitCode, string Output)> RunAsync(Assembly application, params string[] args)
    {
        var startInfo = new ProcessStartInfo("dotnet", [application.Location, .. args])
        {
            RedirectStandardInput = true, // Otherwise, the Worker would wait for a key after an error
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        // All settings must come from the test. The computer and other tests can set them as variables, too,
        // e.g. RateLimiting__PermitLimit.
        foreach (var name in startInfo.Environment.Keys.Where(name => name.Contains("__")).ToList())
            startInfo.Environment.Remove(name);

        using var process = Process.Start(startInfo)!;
        process.StandardInput.Close();
        var output = Task.WhenAll(process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());

        using var timeout = new CancellationTokenSource(MaxWait);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"The application was still running after {MaxWait.TotalSeconds} seconds:\n{string.Concat(await output)}");
        }

        return (process.ExitCode, string.Concat(await output));
    }
}
