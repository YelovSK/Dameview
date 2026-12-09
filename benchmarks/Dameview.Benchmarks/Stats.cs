namespace Dameview.Benchmarks;

internal static class Stats
{
    internal static string Describe(IReadOnlyCollection<double> milliseconds)
    {
        if (milliseconds.Count == 0)
        {
            return "no samples";
        }

        double[] sorted = [.. milliseconds.Order()];
        return $"median {sorted[sorted.Length / 2],6:F0} ms, mean {sorted.Average(),6:F0}, "
            + $"min {sorted[0],6:F0}, max {sorted[^1],6:F0} ({sorted.Length} samples)";
    }
}
