using System.Net;
using System.Runtime.CompilerServices;
using MatCloud.Contract;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Platform;

namespace ThixLauncher.Tests;

/// <summary>
/// The state of the whole test run outside a <see cref="TestData"/>: before the first test, between tests and after a test ended – where work a
/// test left running (a launch, a log line, a saved setting) still lands. It is a computer of its own: a data folder of the run (logs and
/// settings), a computer in memory, no network, the token in memory, the autostart entry in memory, no machine policies. A test that wants the
/// real thing (<see cref="LiveFeedTests"/>) sets it itself and comes back here with <see cref="Isolate"/>; nothing ever sets "null = the real
/// computer" again.
/// </summary>
internal static class TestRun
{
    /// <summary>The data folder of this run (under the temp folder, never the user's ThixLauncher folder).</summary>
    public static string Folder { get; } = Path.Combine(Path.GetTempPath(), "thixlauncher-tests", "run-" + Guid.NewGuid().ToString("N"));

#pragma warning disable CA2255 // the test assembly must be isolated before its first test touches a static of the launcher
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Start()
    {
        Isolate();
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(Folder, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        };
    }

    /// <summary>Points every seam of the launcher at the run, away from the user's computer.</summary>
    public static void Isolate()
    {
        Directory.CreateDirectory(Folder);
        AppPaths.UseDirectoryForTests(Folder);
        AppSystem.UseForTests(new SampleAppSystem());
        AccessPolicy.UsePolicyReaderForTests(_ => false);
        AutostartService.UseInMemoryEntry(false);
        TokenStore.UseMemoryForTests(true);
        CloudHandoff.Folder = Path.Combine(Folder, "handoff");
        ReleaseFeed.HandlerForTests = new OfflineHandler();
        StoreApi.HandlerForTests = new OfflineHandler();
        CloudService.HandlerForTests = () => new OfflineHandler();
        ReleaseSignature.KeysForTests = null;
    }

    /// <summary>No network: every request is answered "503" without leaving the process.</summary>
    private sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { RequestMessage = request });
    }
}
