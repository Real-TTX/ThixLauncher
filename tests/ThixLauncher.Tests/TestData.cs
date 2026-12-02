using MatCloud.Contract;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Platform;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ThixLauncher.Tests;

/// <summary>
/// Every test gets its own data folder, GitHub in memory (<see cref="SampleGitHub"/>), a computer in memory
/// (<see cref="SampleAppSystem"/>), MatCloud in memory (<see cref="SampleCloud"/>, the token in memory, the hand-overs in its own folder), the
/// store of thixapps.de in memory (<see cref="SampleStore"/>, its release key trusted), no
/// machine policies and an autostart entry in memory. Nothing a test does touches the network, the real apps, the registry, the Keychain or the
/// LaunchAgents.
/// </summary>
internal sealed class TestData : IDisposable
{
    static TestData()
    {
        // the test host is no ThixLauncher: the writer of a hang dump is the ThixLauncher.exe next to the tests
        ProblemReports.DumpWriterForTests = DumpWriter;
    }

    public TestData()
    {
        Folder = Path.Combine(Path.GetTempPath(), "thixlauncher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        AppPaths.UseDirectoryForTests(Folder);
        SettingsStore.Reset();
        GitHub = SampleGitHub.WithSampleReleases();
        ReleaseFeed.HandlerForTests = GitHub;
        System = new SampleAppSystem();
        AppSystem.UseForTests(System);
        AccessPolicy.UsePolicyReaderForTests(name => Policies.Contains(name));
        AutostartService.UseInMemoryEntry(false);
        Cloud = new SampleCloud();
        CloudService.HandlerForTests = () => Cloud;
        CloudService.ResetForTests();
        TokenStore.UseMemoryForTests(true);
        CloudHandoff.Folder = Path.Combine(Folder, "handoff");
        Store = new SampleStore(Cloud);
        StoreApi.HandlerForTests = Store;
        ReleaseSignature.KeysForTests = SampleStore.ReleaseKeys;
        CatalogService.ResetForTests();
        AppService.ResetForTests();
    }

    public string Folder { get; }

    public SampleGitHub GitHub { get; }

    public SampleAppSystem System { get; }

    public SampleCloud Cloud { get; }

    /// <summary>The store of thixapps.de in memory (personal apps), trusting the issuer of <see cref="Cloud"/>.</summary>
    public SampleStore Store { get; }

    /// <summary>The machine policies that are set (e.g. "DisableAppChanges").</summary>
    public HashSet<string> Policies { get; } = [];

    /// <summary>ThixLauncher.exe (built next to the tests) as the writer of the dump of process <paramref name="processId"/>.</summary>
    public static System.Diagnostics.ProcessStartInfo DumpWriter(int processId, string path) =>
        new(Path.Combine(AppContext.BaseDirectory, "ThixLauncher.exe"), [ProblemReports.DumpArgument, processId.ToString(), path]);

    public void Dispose()
    {
        CatalogService.ResetForTests();
        AppService.ResetForTests();
        StoreApi.HandlerForTests = null;
        ReleaseSignature.KeysForTests = null;
        ReleaseFeed.HandlerForTests = null;
        CloudService.HandlerForTests = null;
        CloudService.ResetForTests();
        TokenStore.UseMemoryForTests(false);
        CloudHandoff.Folder = CloudHandoff.DefaultFolder();
        AppSystem.UseForTests(null);
        AccessPolicy.UsePolicyReaderForTests(null);
        AutostartService.UseInMemoryEntry(null);
        SettingsStore.Reset();
        AppPaths.UseDirectoryForTests(null);
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
