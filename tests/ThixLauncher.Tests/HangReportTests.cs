using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Tests;

/// <summary>
/// The watchdog's timing, the hang report's text, and its dumps: written by another process from a snapshot, without freezing the
/// launcher, given up at a deadline, at most one per run, three kept.
/// </summary>
public sealed class HangReportTests
{
    private static readonly TimeSpan Threshold = TimeSpan.FromSeconds(8);

    private static long At(double seconds) => (long)(seconds * Stopwatch.Frequency);

    [Fact]
    public void A_hang_begins_when_a_knock_waited_the_threshold_and_ends_when_it_ran()
    {
        var detector = new HangDetector(Threshold);
        for (var second = 0; second <= 7; second++)
        {
            detector.Posted(At(second));
            Assert.Null(detector.Check(At(second)));
        }

        detector.Posted(At(8));
        var started = Assert.IsType<HangDetector.Started>(detector.Check(At(8)));
        Assert.Equal(At(0), started.Since);
        Assert.Equal(8, started.SilentFor.TotalSeconds, 3);

        // still hanging: no second report
        detector.Posted(At(9));
        Assert.Null(detector.Check(At(9)));

        // the UI runs the knocks of seconds 0 to 9 at 11.5 s
        for (var second = 0; second <= 9; second++)
        {
            detector.Answered(At(second), At(11.5));
        }

        detector.Posted(At(12));
        var ended = Assert.IsType<HangDetector.Ended>(detector.Check(At(12)));
        Assert.Equal(11.5, ended.Lasted.TotalSeconds, 3);
        detector.Answered(At(12), At(12));
        Assert.Null(detector.Check(At(13)));
    }

    [Fact]
    public void A_late_watchdog_is_no_hang_when_the_UI_ran_every_knock()
    {
        // the watchdog itself woke late (4.9 s twice, a busy computer): the UI answered each knock at once
        var detector = new HangDetector(Threshold);
        foreach (var second in new[] { 0.0, 4.9, 9.8, 14.7 })
        {
            detector.Posted(At(second));
            detector.Answered(At(second), At(second + 0.01));
            Assert.Null(detector.Check(At(second + 0.02)));
        }
    }

    [Fact]
    public void Sleep_forgets_the_knocks_before_it()
    {
        var detector = new HangDetector(Threshold);
        detector.Posted(At(0));
        detector.Slept();
        detector.Posted(At(100));
        Assert.Null(detector.Check(At(101)));
    }

    [Fact]
    public void The_report_says_what_the_UI_thread_did_what_ran_and_the_newest_log_lines()
    {
        var details = UiWatchdog.ReportDetails(
            new UiThreadState(TimeSpan.FromSeconds(0.2), TimeSpan.FromSeconds(9), AnswersMessages: false, IsHungWindow: true),
            ["thixclip: Updating – Herunterladen (40 %)"],
            ["12:00:01.000 INFO  Updating thixclip 0.1.12-20261115 (ThixClipSetup.exe)"]);
        var text = string.Join("\n", details);
        Assert.Contains("Der UI-Thread wartete (0,2 s Rechenzeit in den letzten 9 s) und nahm keine Fenster-Nachrichten an", text);
        Assert.Contains("„Keine Rückmeldung“", text);
        Assert.Contains("  - thixclip: Updating – Herunterladen (40 %)", text);
        Assert.Contains("  12:00:01.000 INFO  Updating thixclip", text);

        Assert.StartsWith("Der UI-Thread rechnete (8,5 s Rechenzeit in den letzten 9 s) – eine lange Arbeit",
            UiWatchdog.Describe(new UiThreadState(TimeSpan.FromSeconds(8.5), TimeSpan.FromSeconds(9), AnswersMessages: false, IsHungWindow: false)));
        Assert.Contains("nahm dabei Fenster-Nachrichten an",
            UiWatchdog.Describe(new UiThreadState(TimeSpan.FromSeconds(0.1), TimeSpan.FromSeconds(9), AnswersMessages: true, IsHungWindow: false)));
        Assert.Equal("nicht ermittelt (nur unter Windows).", UiWatchdog.Describe(null));
    }

    [Fact]
    public async Task The_activity_names_the_apps_being_changed_and_the_log_keeps_its_newest_lines()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        Assert.Equal(["Keine Aktion an den Apps."], AppService.DescribeActivity());

        data.System.Hold = new TaskCompletionSource();
        var installing = AppService.InstallAsync("thixnote");
        for (var round = 0; round < 500 && AppService.Get("thixnote").State != AppState.Installing; round++)
        {
            await Task.Delay(10);
        }

        Assert.Contains(AppService.DescribeActivity(), line => line.StartsWith("thixnote: Installing", StringComparison.Ordinal));
        data.System.Hold.TrySetResult();
        await installing;

        Log.Info("the newest line");
        Assert.EndsWith("INFO  the newest line", Log.Recent(3)[^1]);
    }

    [Fact]
    public void Only_the_newest_three_dumps_stay()
    {
        using var data = new TestData();
        Directory.CreateDirectory(AppPaths.LogDirectory);
        for (var day = 20; day <= 24; day++)
        {
            File.WriteAllText(Path.Combine(AppPaths.LogDirectory, $"hang-202611{day}-120000.dmp"), "dump");
        }

        ProblemReports.RemoveOldDumps(ProblemReports.KeptDumps);
        Assert.Equal(["hang-20261122-120000.dmp", "hang-20261123-120000.dmp", "hang-20261124-120000.dmp"],
            Directory.GetFiles(AppPaths.LogDirectory, "hang-*.dmp").Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_hang_report_without_a_dump_has_its_details()
    {
        using var data = new TestData();
        var report = ProblemReports.WriteHang(TimeSpan.FromSeconds(9), ["Oberfläche: Der UI-Thread wartete."], withDump: false);
        Assert.NotNull(report);
        Assert.Equal(TimeSpan.Zero, report.DumpPause);
        var text = File.ReadAllText(report.Path);
        Assert.StartsWith("ThixLauncher hat 9 Sekunden lang nicht reagiert", text.TrimStart('﻿'));
        Assert.Contains("Oberfläche: Der UI-Thread wartete.", text);
        Assert.DoesNotContain("Speicherabbild", text);
    }

    [Fact]
    public void The_dump_is_written_by_another_process_from_a_snapshot_once_per_run_and_never_more_than_three_are_kept()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var data = new TestData();
        Directory.CreateDirectory(AppPaths.LogDirectory);
        for (var day = 20; day <= 22; day++)
        {
            File.WriteAllText(Path.Combine(AppPaths.LogDirectory, $"hang-202611{day}-120000.dmp"), "dump");
        }

        ProblemReports.ResetDumpForTests();
        using var load = new Load();
        try
        {
            // the launcher is busy meanwhile (native heap, garbage collections), and a thread ticks every 10 ms: the dump must
            // not stop it for long – and however it goes, it ends here (a hang fails this test, never the whole run)
            var first = RunWithin(TimeSpan.FromSeconds(180), () => ProblemReports.WriteHang(TimeSpan.FromSeconds(9), ["Oberfläche: Test."]))!;
            var longestGap = load.Stop();

            var dump = Path.ChangeExtension(first.Path, ".dmp");
            Assert.True(File.Exists(dump) && new FileInfo(dump).Length > 1024 * 1024, "no dump written: " + File.ReadAllText(first.Path));
            if (Environment.GetEnvironmentVariable("THIXLAUNCHER_KEEP_DUMP") is { Length: > 0 } keep)
            {
                File.Copy(dump, keep, overwrite: true); // to look at it with dotnet-dump analyze (clrstack -all)
            }

            // it is a dump of this process, taken while it ran: its threads (the ticker among them), the runtime, the memory
            var content = Minidump.Read(dump);
            Assert.Contains(load.TickerThreadId, content.ThreadIds);
            Assert.Contains(content.Modules, module => Path.GetFileName(module).Equals("coreclr.dll", StringComparison.OrdinalIgnoreCase));
            Assert.True(content.MemoryRanges > 100, $"the dump holds {content.MemoryRanges} memory ranges");
            Assert.NotEqual(Environment.ProcessId, ProblemReports.LastDumpWriter);
            Assert.True(HasEnded(ProblemReports.LastDumpWriter), "the writer of the dump still runs");

            Assert.True(first.DumpPause < TimeSpan.FromSeconds(1), $"the snapshot held the process for {first.DumpPause}");
            Assert.True(longestGap < TimeSpan.FromSeconds(1), $"a thread stood still for {longestGap} while the dump was written");
            Assert.Contains("Speicherabbild dieses Moments", File.ReadAllText(first.Path));
            Assert.Equal(ProblemReports.KeptDumps, Directory.GetFiles(AppPaths.LogDirectory, "hang-*.dmp").Length);

            // a second hang of the same run: no second dump
            Thread.Sleep(1100); // a report of its own (the name has the second)
            var second = ProblemReports.WriteHang(TimeSpan.FromSeconds(9), ["Oberfläche: Test."])!;
            Assert.False(File.Exists(Path.ChangeExtension(second.Path, ".dmp")));
            Assert.Contains("schon eines geschrieben", File.ReadAllText(second.Path));
        }
        finally
        {
            ProblemReports.ResetDumpForTests();
        }
    }

    [Fact]
    public void A_writer_that_does_not_finish_is_stopped_at_its_deadline_and_leaves_no_dump()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var data = new TestData();
        Directory.CreateDirectory(AppPaths.LogDirectory);
        ProblemReports.ResetDumpForTests();
        var deadline = ProblemReports.DumpDeadline;
        // a writer that hangs (as dbghelp might): it has begun its file and never ends
        ProblemReports.DumpWriterForTests = (_, path) => new ProcessStartInfo("powershell.exe",
            ["-NoProfile", "-NonInteractive", "-Command", $"Set-Content -LiteralPath '{path}' -Value begun; Start-Sleep -Seconds 120"]);
        ProblemReports.DumpDeadline = TimeSpan.FromSeconds(10);
        try
        {
            var clock = Stopwatch.StartNew();
            var report = RunWithin(TimeSpan.FromSeconds(60), () => ProblemReports.WriteHang(TimeSpan.FromSeconds(9), ["Oberfläche: Test."]))!;
            Assert.True(clock.Elapsed >= TimeSpan.FromSeconds(10) && clock.Elapsed < TimeSpan.FromSeconds(30),
                $"{clock.Elapsed.TotalSeconds:0.0} s (test began {DateTime.Now - clock.Elapsed:HH:mm:ss.fff}): {string.Join(" | ", Log.Recent(6))}");
            Assert.True(HasEnded(ProblemReports.LastDumpWriter), "the writer of the dump was not stopped");
            Assert.False(File.Exists(Path.ChangeExtension(report.Path, ".dmp")), "the unfinished dump stayed");
            Assert.Contains("Das Speicherabbild konnte nicht geschrieben werden", File.ReadAllText(report.Path));
            Assert.Equal(TimeSpan.Zero, report.DumpPause);
        }
        finally
        {
            ProblemReports.DumpWriterForTests = TestData.DumpWriter;
            ProblemReports.DumpDeadline = deadline;
            ProblemReports.ResetDumpForTests();
        }
    }

    [Fact]
    public void The_writer_of_a_dump_takes_a_process_id_and_a_full_dmp_path_only()
    {
        Assert.Equal(2, ProblemReports.WriteDumpOf([]));
        Assert.Equal(2, ProblemReports.WriteDumpOf(["eins", Path.Combine(Path.GetTempPath(), "a.dmp")]));
        Assert.Equal(2, ProblemReports.WriteDumpOf(["-1", Path.Combine(Path.GetTempPath(), "a.dmp")]));
        Assert.Equal(2, ProblemReports.WriteDumpOf(["1", "a.dmp"]));
        Assert.Equal(2, ProblemReports.WriteDumpOf(["1", Path.Combine(Path.GetTempPath(), "a.txt")]));
    }

    /// <summary>Runs <paramref name="action"/> on a thread of its own and fails when it takes longer than <paramref name="limit"/>.</summary>
    private static T RunWithin<T>(TimeSpan limit, Func<T> action)
    {
        var task = Task.Factory.StartNew(action, TaskCreationOptions.LongRunning);
        Assert.True(task.Wait(limit), $"still running after {limit.TotalSeconds:0} s");
        return task.Result;
    }

    private static bool HasEnded(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    /// <summary>
    /// What a launcher does while its dump is taken: threads that allocate and free native and managed memory (the process heap's
    /// lock, garbage collections) and one that ticks every 10 ms and measures its longest gap.
    /// </summary>
    private sealed class Load : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly List<Thread> _threads = [];
        private long _longestGap;
        private volatile int _tickerThreadId;

        public Load()
        {
            for (var index = 0; index < 4; index++)
            {
                var seed = index;
                Start(() =>
                {
                    var random = new Random(seed);
                    var kept = new List<byte[]>();
                    while (!_stop.IsCancellationRequested)
                    {
                        var native = Marshal.AllocHGlobal(random.Next(2) == 0 ? random.Next(16, 4096) : random.Next(32 * 1024, 512 * 1024));
                        Marshal.FreeHGlobal(native);
                        kept.Add(new byte[random.Next(16, 128 * 1024)]);
                        if (kept.Count > 100)
                        {
                            kept.Clear();
                        }
                    }
                });
            }

            Start(() =>
            {
                _tickerThreadId = GetCurrentThreadId();
                var last = Stopwatch.GetTimestamp();
                while (!_stop.IsCancellationRequested)
                {
                    Thread.Sleep(10);
                    var now = Stopwatch.GetTimestamp();
                    var gap = now - last;
                    if (gap > Interlocked.Read(ref _longestGap))
                    {
                        Interlocked.Exchange(ref _longestGap, gap);
                    }

                    last = now;
                }
            });
            while (_tickerThreadId == 0)
            {
                Thread.Sleep(10);
            }

            Thread.Sleep(100);
        }

        /// <summary>The native id of the ticking thread.</summary>
        public int TickerThreadId => _tickerThreadId;

        /// <summary>Ends the load; returns the ticker's longest gap.</summary>
        public TimeSpan Stop()
        {
            _stop.Cancel();
            foreach (var thread in _threads)
            {
                thread.Join();
            }

            return Stopwatch.GetElapsedTime(0, Interlocked.Read(ref _longestGap));
        }

        public void Dispose()
        {
            Stop();
            _stop.Dispose();
        }

        private void Start(Action work)
        {
            var thread = new Thread(() => work()) { IsBackground = true };
            _threads.Add(thread);
            thread.Start();
        }

        [DllImport("kernel32.dll")]
        private static extern int GetCurrentThreadId();
    }

    /// <summary>The parts of a minidump file the test looks at: thread ids, module names, the number of memory ranges (both lists).</summary>
    private sealed record Minidump(IReadOnlyList<int> ThreadIds, IReadOnlyList<string> Modules, long MemoryRanges)
    {
        public static Minidump Read(string path)
        {
            const int threadList = 3, moduleList = 4, memoryList = 5, memory64List = 9, moduleSize = 108;
            using var reader = new BinaryReader(File.OpenRead(path), Encoding.Unicode);
            Assert.Equal(0x504D444Du, reader.ReadUInt32()); // "MDMP"
            reader.ReadUInt32();
            var streams = reader.ReadUInt32();
            var directory = reader.ReadUInt32();
            var threads = new List<int>();
            var modules = new List<string>();
            long ranges = 0;
            for (var index = 0u; index < streams; index++)
            {
                reader.BaseStream.Position = directory + index * 12;
                var type = reader.ReadUInt32();
                reader.ReadUInt32();
                var at = reader.ReadUInt32();
                reader.BaseStream.Position = at;
                switch (type)
                {
                    case threadList:
                        var threadCount = reader.ReadUInt32();
                        for (var thread = 0u; thread < threadCount; thread++)
                        {
                            reader.BaseStream.Position = at + 4 + thread * 48; // MINIDUMP_THREAD, ThreadId first
                            threads.Add(reader.ReadInt32());
                        }

                        break;

                    case moduleList:
                        var moduleCount = reader.ReadUInt32();
                        for (var module = 0u; module < moduleCount; module++)
                        {
                            reader.BaseStream.Position = at + 4 + module * moduleSize + 20; // MINIDUMP_MODULE.ModuleNameRva
                            reader.BaseStream.Position = reader.ReadUInt32();
                            var bytes = reader.ReadUInt32();
                            modules.Add(Encoding.Unicode.GetString(reader.ReadBytes((int)bytes)));
                        }

                        break;

                    case memoryList:
                        ranges += reader.ReadUInt32();
                        break;

                    case memory64List:
                        ranges += (long)reader.ReadUInt64();
                        break;
                }
            }

            return new Minidump(threads, modules, ranges);
        }
    }
}
