using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace Pinly
{
    internal static partial class Tests
    {
        private static int MeasureRefresh()
        {
            state = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "refresh-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(state);
            var slowWindows = new List<Fixture>();
            try
            {
                var policy = new WindowPolicy((uint)Process.GetCurrentProcess().Id, new Settings());
                var manager = new PinManager(new StateStore(state));
                using (var tracker = new Tracker(policy, manager))
                using (var process = Process.GetCurrentProcess())
                {
                    for (int index = 0; index < 4; index++) slowWindows.Add(Open("slow-" + index));
                    if (slowWindows.Any(window => window.Window == IntPtr.Zero || !policy.Eligible(window.Window)))
                        throw new InvalidOperationException("Expected four eligible slow windows");
                    var timings = new List<double>();
                    double TimeRefresh()
                    {
                        var elapsed = Stopwatch.StartNew();
                        tracker.Refresh();
                        return elapsed.Elapsed.TotalMilliseconds;
                    }
                    for (int index = 0; index < 20; index++)
                    {
                        policy.ClearCache();
                        timings.Add(TimeRefresh());
                        Thread.Sleep(45);
                    }
                    timings.Sort();
                    process.Refresh();
                    var startCpu = process.TotalProcessorTime;
                    long startWorking = process.WorkingSet64, startPrivate = process.PrivateMemorySize64;
                    int startHandles = process.HandleCount;
                    var elapsedWarm = Stopwatch.StartNew();
                    while (elapsedWarm.ElapsedMilliseconds < 10000)
                    {
                        TimeRefresh();
                        Thread.Sleep(100);
                    }
                    process.Refresh();
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "slow_windows=4 cold_samples=20 median_ms={0:F2} p95_ms={1:F2} max_ms={2:F2}",
                        (timings[9] + timings[10]) / 2, timings[18], timings[19]));
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "active_seconds={0:F2} cpu_ms={1:F2} working_mib={2:F2}->{3:F2} private_mib={4:F2}->{5:F2} handles={6}->{7}",
                        elapsedWarm.Elapsed.TotalSeconds, (process.TotalProcessorTime - startCpu).TotalMilliseconds,
                        startWorking / 1048576.0, process.WorkingSet64 / 1048576.0,
                        startPrivate / 1048576.0, process.PrivateMemorySize64 / 1048576.0, startHandles, process.HandleCount));
                    Console.WriteLine("cold_ms=" + string.Join(",", timings.Select(value => value.ToString("F2", CultureInfo.InvariantCulture))));
                }
                return 0;
            }
            finally
            {
                foreach (var fixture in slowWindows) fixture.Dispose();
                Directory.Delete(state, true);
            }
        }
    }
}
