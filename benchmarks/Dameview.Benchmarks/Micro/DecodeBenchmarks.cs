using BenchmarkDotNet.Attributes;
using Dameview.Imaging;
using Dameview.Imaging.Decoding;

namespace Dameview.Benchmarks.Micro;

/// <summary>
/// Decodes an image the way a static image is loaded, with the file already in the Windows
/// file cache, so this is the CPU part of a load.
/// </summary>
public class DecodeBenchmarks
{
    private ImageDecoder _decoder = null!;

    [ParamsSource(nameof(Images))]
    public SampleImage Image { get; set; } = null!;

    public static IEnumerable<SampleImage> Images() => SampleImage.Still();

    [GlobalSetup]
    public void Setup()
    {
        _decoder = new ImageDecoder();
        _ = File.ReadAllBytes(Image.FilePath);
    }

    [GlobalCleanup]
    public void Cleanup() => _decoder.Dispose();

    [Benchmark]
    public int OpenAndDecode()
    {
        using ImageDecoder.OpenedImage opened = _decoder.Open(Image.FilePath);
        opened.ReadIntoMemory();
        using DecodedImageUpload upload = opened.DecodeUpload();
        return upload.Width;
    }
}
