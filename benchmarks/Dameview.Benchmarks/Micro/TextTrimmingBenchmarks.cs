using System.Drawing;
using BenchmarkDotNet.Attributes;
using Dameview.UI.Foundation;
using Vortice.DirectWrite;
using static Vortice.DirectWrite.DWrite;

namespace Dameview.Benchmarks.Micro;

/// <summary>Shaping a gallery label whose box changes width every time, as while dragging the splitter.</summary>
[MemoryDiagnoser]
public class TextTrimmingBenchmarks
{
    private const float BoxHeight = 18.0f;

    // More widths than the cache holds, so every call shapes the label again.
    private const int Widths = 4096;

    private IDWriteFactory1 _factory = null!;
    private UiTextLayoutCache _cache = null!;
    private UiFont _font;
    private string _name = null!;
    private int _step;

    // Against DirectWrite's own end trimming.
    [Params(false, true)]
    public bool Middle { get; set; }

    [Params(false, true)]
    public bool Overflows { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _factory = DWriteCreateFactory<IDWriteFactory1>();
        _cache = new UiTextLayoutCache(_factory);
        _font = new UiFont(12.0f, Alignment: TextAlignment.Center, Trimming: Middle ? UiTextTrimming.Middle : UiTextTrimming.End);
        _name = Overflows ? "RA000681-20260619-DxO_DeepPRIME XD2s_edited.jpg" : "IMG_0042.jpg";
    }

    [Benchmark]
    public float Shape()
    {
        float width = 110.0f + (_step++ % Widths * 0.01f);
        // DirectWrite shapes lazily, so reading the metrics makes it do the work drawing would.
        return _cache.Get(_name, _font, new SizeF(width, BoxHeight)).Metrics.Width;
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _cache.Dispose();
        _factory.Dispose();
    }
}
