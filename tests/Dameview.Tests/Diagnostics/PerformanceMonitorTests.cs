using System.Diagnostics;
using Dameview.Diagnostics;

namespace Dameview.Tests.Diagnostics;

[TestClass]
public sealed class PerformanceMonitorTests
{
    [TestMethod]
    public void SnapshotSummarizesTheActiveFrameWindow()
    {
        var monitor = new PerformanceMonitor { Enabled = true };

        monitor.Record(Timing(0.0, 1.0));
        monitor.Record(Timing(2.0, 1.2));
        monitor.Record(Timing(4.0, 1.4));

        PerformanceSnapshot snapshot = monitor.Snapshot;
        Assert.AreEqual(2, snapshot.SampleCount);
        Assert.AreEqual(500.0, snapshot.FramesPerSecond, 0.01);
        Assert.AreEqual(2.0, snapshot.Frame.AverageMilliseconds, 0.01);
        Assert.AreEqual(2.0, snapshot.Frame.MaximumMilliseconds, 0.01);
        Assert.AreEqual(1.3, snapshot.Cpu.AverageMilliseconds, 0.01);
        Assert.AreEqual(1.4, snapshot.Cpu.MaximumMilliseconds, 0.01);
        Assert.AreEqual(0.6, snapshot.Gpu!.Value.AverageMilliseconds, 0.01);
        Assert.AreEqual(0.7, snapshot.Gpu!.Value.MaximumMilliseconds, 0.01);
    }

    [TestMethod]
    public void IdleGapStartsANewActiveFrameWindow()
    {
        var monitor = new PerformanceMonitor { Enabled = true };

        monitor.Record(Timing(0.0, 1.0));
        monitor.Record(Timing(2.0, 1.0));
        monitor.Record(Timing(1000.0, 1.0));

        Assert.AreEqual(0, monitor.Snapshot.SampleCount);

        monitor.Record(Timing(1002.0, 1.0));

        Assert.AreEqual(1, monitor.Snapshot.SampleCount);
        Assert.AreEqual(500.0, monitor.Snapshot.FramesPerSecond, 0.01);
    }

    [TestMethod]
    public void MemoryStaysCurrentWhileNoFramesAreTimed()
    {
        var monitor = new PerformanceMonitor { Enabled = true };
        monitor.Record(Timing(0.0, 1.0) with { Memory = new ProcessMemoryUsage(100, 10) });
        monitor.Record(Timing(1000.0, 1.0) with { Memory = new ProcessMemoryUsage(200, 20) });

        Assert.AreEqual(0, monitor.Snapshot.SampleCount);
        Assert.AreEqual(new ProcessMemoryUsage(200, 20), monitor.Memory.Process);
    }

    [TestMethod]
    public void GpuAverageExcludesUnavailableSamples()
    {
        var monitor = new PerformanceMonitor { Enabled = true };
        monitor.Record(Timing(0, 1));
        monitor.Record(Timing(2, 1) with
        {
            GpuTime = TimeSpan.FromMilliseconds(2.0),
        });
        monitor.Record(Timing(4, 1) with { GpuTime = null });
        monitor.Record(Timing(6, 1) with
        {
            GpuTime = TimeSpan.FromMilliseconds(2.4),
        });

        Assert.AreEqual(2.2, monitor.Snapshot.Gpu!.Value.AverageMilliseconds, 0.001);
        Assert.AreEqual(2.4, monitor.Snapshot.Gpu!.Value.MaximumMilliseconds, 0.001);
    }

    // Each phase is measured, so none of them may absorb time belonging to another. Whatever
    // is left over is reported on its own rather than folded into the nearest phase.
    [TestMethod]
    public void EveryPhaseIsReportedAsMeasuredAndTheRemainderShowsSeparately()
    {
        var monitor = new PerformanceMonitor { Enabled = true };
        for (int frame = 0; frame < 3; frame++)
        {
            monitor.Record(Timing(frame * 10.0, 5.0) with
            {
                UpdateTime = TimeSpan.FromMilliseconds(0.5),
                LayoutTime = TimeSpan.FromMilliseconds(3.0),
                DrawTime = TimeSpan.FromMilliseconds(1.0),
                SubmitTime = TimeSpan.FromMilliseconds(0.2),
                LayoutPasses = 1,
                AllocatedBytes = 1024,
            });
        }

        PerformanceSnapshot snapshot = monitor.Snapshot;

        Assert.AreEqual(0.5, snapshot.Phases.UpdateMilliseconds, 0.001);
        Assert.AreEqual(3.0, snapshot.Phases.LayoutMilliseconds, 0.001);
        Assert.AreEqual(1.0, snapshot.Phases.DrawMilliseconds, 0.001);
        Assert.AreEqual(0.2, snapshot.Phases.SubmitMilliseconds, 0.001);
        Assert.AreEqual(0.3, snapshot.Phases.OtherMilliseconds, 0.001);
    }

    // A frame whose phases somehow add up to more than the whole must not report a negative
    // remainder.
    [TestMethod]
    public void PhasesThatOverrunTheFrameReportNoRemainderRatherThanNegative()
    {
        var monitor = new PerformanceMonitor { Enabled = true };
        monitor.Record(Timing(0.0, 1.0));
        monitor.Record(Timing(10.0, 1.0) with { LayoutTime = TimeSpan.FromMilliseconds(9.0) });

        Assert.AreEqual(0.0, monitor.Snapshot.Phases.OtherMilliseconds, 0.001);
    }

    private static PerformanceFrameTiming Timing(double startedMilliseconds, double cpuMilliseconds) =>
        new(
            (long)(startedMilliseconds * Stopwatch.Frequency / 1000.0),
            TimeSpan.FromMilliseconds(cpuMilliseconds),
            TimeSpan.FromMilliseconds(startedMilliseconds / 10.0 + 0.3));
}
