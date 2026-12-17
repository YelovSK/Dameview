using Vortice.DirectWrite;

namespace Dameview.UI.Foundation;

/// <summary>What happens to single-line text that overflows its box.</summary>
internal enum UiTextTrimming
{
    None,
    End,
    /// <summary>Keeps both ends, which suits names that share a start or an end with their neighbours.</summary>
    Middle,
}

/// <summary>Picks which characters survive a middle cut, from the widths a layout of the whole text measured.</summary>
/// <remarks>
/// Working from those widths needs no layout per attempt. Two neighbours brought together by the cut
/// can sit a little differently than they did apart, so the caller checks the result and drops more if needed.
/// Clusters are whole characters as DirectWrite shaped them, so a cut never splits one.
/// </remarks>
internal static class MiddleEllipsis
{
    internal const string Ellipsis = "…";

    /// <summary>The most clusters that fit in <paramref name="width"/>, which excludes the ellipsis.</summary>
    internal static int CountFitting(ReadOnlySpan<ClusterMetrics> clusters, float width)
    {
        int head = 0;
        int tail = 0;
        float used = 0.0f;
        // Each extra cluster grows either the head or the tail by one.
        for (int kept = 1; kept < clusters.Length; kept++)
        {
            bool growsHead = HeadCount(kept) > head;
            float added = growsHead ? clusters[head].Width : clusters[^(tail + 1)].Width;
            if (used + added > width)
            {
                return kept - 1;
            }

            used += added;
            if (growsHead)
            {
                head++;
            }
            else
            {
                tail++;
            }
        }

        return clusters.Length - 1;
    }

    internal static string Join(string text, ReadOnlySpan<ClusterMetrics> clusters, int kept)
    {
        int head = HeadCount(kept);
        int headLength = 0;
        foreach (ClusterMetrics cluster in clusters[..head])
        {
            headLength += cluster.Length;
        }

        int tailLength = 0;
        foreach (ClusterMetrics cluster in clusters[^(kept - head)..])
        {
            tailLength += cluster.Length;
        }

        return string.Concat(text.AsSpan(0, headLength), Ellipsis, text.AsSpan(text.Length - tailLength));
    }

    // Three fifths from the start: it is read first, and camera file names keep their counter there.
    private static int HeadCount(int kept) => ((kept * 3) + 4) / 5;
}
