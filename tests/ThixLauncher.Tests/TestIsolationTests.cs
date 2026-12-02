using MatCloud.Contract;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Platform;

namespace ThixLauncher.Tests;

/// <summary>
/// The tests never reach the user's computer: not while a test runs (<see cref="TestData"/>) and not between or after tests
/// (<see cref="TestRun"/>), where work a test left running – a launch, a log line, a saved setting – still lands.
/// </summary>
public sealed class TestIsolationTests
{
    /// <summary>The user's own ThixLauncher folder, which no test may write.</summary>
    private static string RealDataDirectory => OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", AppInfo.ProductName)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.ProductName);

    [Fact]
    public void Outside_a_test_everything_points_at_the_test_run_and_never_at_the_real_computer()
    {
        AssertIsolatedInTheRun();
    }

    [Fact]
    public void After_a_test_ended_everything_points_at_the_test_run_again()
    {
        using (var data = new TestData())
        {
            Assert.Equal(data.Folder, AppPaths.DataDirectory);
            Assert.Same(data.System, AppSystem.Current);
        }

        AssertIsolatedInTheRun();
    }

    [Fact]
    public async Task What_a_test_leaves_running_lands_in_the_test_run_and_not_in_the_real_log()
    {
        var marker = "isolation-" + Guid.NewGuid().ToString("N");
        var running = new TaskCompletionSource();
        Task late;
        using (new TestData())
        {
            late = Task.Run(async () =>
            {
                await running.Task;
                Log.Info(marker);
            });
        }

        // the test above has ended; its work goes on
        running.SetResult();
        await late;

        var runLog = Path.Combine(TestRun.Folder, "logs", $"thixlauncher-{DateTime.Now:yyyyMMdd}.log");
        Assert.Contains(marker, await File.ReadAllTextAsync(runLog));
        var realLogs = Path.Combine(RealDataDirectory, "logs");
        if (Directory.Exists(realLogs))
        {
            foreach (var file in Directory.EnumerateFiles(realLogs, "*.log"))
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                Assert.DoesNotContain(marker, await reader.ReadToEndAsync());
            }
        }
    }

    [Fact]
    public async Task Without_a_test_no_request_leaves_the_process()
    {
        var answer = await ReleaseFeed.Http.GetAsync("https://api.github.com/repos/Real-TTX/ThixLauncher/releases");
        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, answer.StatusCode);
    }

    private static void AssertIsolatedInTheRun()
    {
        Assert.True(AppPaths.HasOverride);
        Assert.Equal(TestRun.Folder, AppPaths.DataDirectory);
        Assert.StartsWith(TestRun.Folder, AppPaths.LogDirectory);
        Assert.False(AppPaths.DataDirectory.StartsWith(RealDataDirectory, StringComparison.OrdinalIgnoreCase));
        Assert.IsType<SampleAppSystem>(AppSystem.Current);
        Assert.StartsWith(TestRun.Folder, CloudHandoff.Folder);
        Assert.NotEqual(CloudHandoff.DefaultFolder(), CloudHandoff.Folder);
        Assert.NotNull(ReleaseFeed.HandlerForTests);
        Assert.NotNull(StoreApi.HandlerForTests);
        Assert.NotNull(CloudService.HandlerForTests);
    }
}
