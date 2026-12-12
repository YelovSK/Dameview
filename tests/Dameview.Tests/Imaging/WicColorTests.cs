using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Dameview.Imaging.Decoding;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class WicColorTests
{
    // sRGB's primaries adapted to D50, the profile connection space.
    private static readonly double[] SrgbRed = [0.4361, 0.2225, 0.0139];
    private static readonly double[] SrgbGreen = [0.3851, 0.7169, 0.0971];
    private static readonly double[] SrgbBlue = [0.1431, 0.0606, 0.7141];

    // A profile whose first channel is sRGB green and second is sRGB red.
    private static readonly byte[] SwappedProfile = CreateProfile(red: SrgbGreen, green: SrgbRed, blue: SrgbBlue, GammaCurve);

    private static byte[] GammaCurve => [.. "curv"u8, 0, 0, 0, 0, 0, 0, 0, 1, 0x02, 0x33];

    [TestMethod]
    public void EmbeddedProfileIsConvertedToSrgbWhileDecoding()
    {
        byte[] pixel = DecodePixel([255, 0, 0], SwappedProfile);

        Assert.IsTrue(pixel[1] >= 240 && pixel[2] <= 16, $"BGRA was {string.Join(", ", pixel)}");
    }

    [TestMethod]
    public void TranslucentPixelsAreConvertedBeforeBeingPremultiplied()
    {
        byte[] pixel = DecodePixel([255, 0, 0, 128], SwappedProfile);

        // Converting already premultiplied colour would darken it to about a quarter.
        Assert.IsTrue(pixel[1] is >= 120 and <= 130 && pixel[3] == 128, $"BGRA was {string.Join(", ", pixel)}");
    }

    [TestMethod]
    public void ProfileThatIsSrgbConvertsNothing()
    {
        // The sRGB curve as ICC writes it: function 3, with gamma, a, b, c and d.
        double[] parameters = [2.4, 1 / 1.055, 0.055 / 1.055, 1 / 12.92, 0.04045];
        byte[] curve = [.. "para"u8, 0, 0, 0, 0, 0, 3, 0, 0, .. parameters.SelectMany(Fixed)];

        MatrixProfile? profile = MatrixProfileConversion.TryParse(CreateProfile(SrgbRed, SrgbGreen, SrgbBlue, curve));

        Assert.IsTrue(profile?.IsSrgb);
    }

    [TestMethod]
    public void ProfileWithoutMatrixIsConvertedByWic()
    {
        byte[] linear = CreateProfile("GRAY", ("kTRC", [.. "curv"u8, 0, 0, 0, 0, 0, 0, 0, 1, 0x01, 0x00]));

        byte[] pixel = DecodePixel([128], linear);

        // Half of linear light is about three quarters once sRGB-encoded.
        Assert.IsTrue(pixel[0] is >= 180 and <= 195 && pixel[0] == pixel[1] && pixel[1] == pixel[2], $"BGRA was {string.Join(", ", pixel)}");
    }

    [TestMethod]
    public void ProfileWicRejectsLeavesPixelsAsTheyAre()
    {
        byte[] broken = CreateProfile(SrgbGreen, SrgbRed, SrgbBlue, GammaCurve);
        // Renames the red primary's tag, so the profile claims a lookup table that holds no table.
        int redPrimaryEntry = 128 + 4 + (3 * 12);
        "A2B0"u8.CopyTo(broken.AsSpan(redPrimaryEntry));

        byte[] pixel = DecodePixel([255, 0, 0], broken);

        CollectionAssert.AreEqual(new byte[] { 0, 0, 255, 255 }, pixel);
    }

    private static byte[] DecodePixel(byte[] samples, byte[] profile)
    {
        using var stream = new MemoryStream(CreatePng(samples, profile));
        using var decoder = new WicDecoder();
        return decoder.Decode(stream).Pixels[..4];
    }

    private static byte[] CreatePng(byte[] samples, byte[] profile)
    {
        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, 1);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), 1);
        header[8] = 8;
        header[9] = samples.Length switch
        {
            1 => 0,
            3 => 2,
            _ => 6,
        };
        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "iCCP", [.. "test\0\0"u8, .. Compress(profile)]);
        WriteChunk(png, "IDAT", Compress([0, .. samples]));
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static byte[] Fixed(double value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, (int)Math.Round(value * 65536));
        return bytes;
    }

    private static byte[] Compress(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal))
        {
            zlib.Write(data);
        }

        return output.ToArray();
    }

    private static void WriteChunk(Stream png, string type, byte[] data)
    {
        byte[] typeAndData = [.. Encoding.ASCII.GetBytes(type), .. data];
        byte[] number = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        png.Write(typeAndData);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc32(typeAndData));
        png.Write(number);
    }

    private static uint Crc32(byte[] data)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
        }

        return ~crc;
    }

    // A minimal version 2 display profile: three primaries and a tone curve shared by all channels.
    private static byte[] CreateProfile(double[] red, double[] green, double[] blue, byte[] curve) =>
        CreateProfile(
            "RGB ",
            ("rXYZ", Xyz(red)),
            ("gXYZ", Xyz(green)),
            ("bXYZ", Xyz(blue)),
            ("rTRC", curve),
            ("gTRC", curve),
            ("bTRC", curve));

    private static byte[] CreateProfile(string colorSpace, params (string Signature, byte[] Data)[] colorTags)
    {
        (string Signature, byte[] Data)[] tags =
        [
            ("desc", Description("test")),
            ("cprt", [.. "text"u8, 0, 0, 0, 0, .. "none\0"u8]),
            ("wtpt", Xyz([0.9642, 1.0, 0.8249])),
            .. colorTags,
        ];

        int offset = 128 + 4 + (tags.Length * 12);
        var table = new List<byte>();
        var data = new List<byte>();
        table.AddRange(BigEndian(tags.Length));
        foreach ((string signature, byte[] tag) in tags)
        {
            table.AddRange(Encoding.ASCII.GetBytes(signature));
            table.AddRange(BigEndian(offset + data.Count));
            table.AddRange(BigEndian(tag.Length));
            data.AddRange(tag);
            while (data.Count % 4 != 0)
            {
                data.Add(0);
            }
        }

        byte[] profile = new byte[offset + data.Count];
        BinaryPrimitives.WriteInt32BigEndian(profile, profile.Length);
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(8), 0x02100000);
        Encoding.ASCII.GetBytes("mntr" + colorSpace + "XYZ ").CopyTo(profile.AsSpan(12));
        "acsp"u8.CopyTo(profile.AsSpan(36));
        Xyz([0.9642, 1.0, 0.8249]).AsSpan(8).CopyTo(profile.AsSpan(68));
        table.CopyTo(profile, 128);
        data.CopyTo(profile, offset);
        return profile;
    }

    private static byte[] Description(string text)
    {
        var tag = new List<byte>();
        tag.AddRange("desc\0\0\0\0"u8.ToArray());
        tag.AddRange(BigEndian(text.Length + 1));
        tag.AddRange(Encoding.ASCII.GetBytes(text + "\0"));
        tag.AddRange(new byte[4 + 4 + 2 + 1 + 67]);
        return [.. tag];
    }

    private static byte[] Xyz(double[] value)
    {
        byte[] tag = new byte[20];
        "XYZ "u8.CopyTo(tag);
        for (int i = 0; i < 3; i++)
        {
            BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(8 + (i * 4)), (int)Math.Round(value[i] * 65536));
        }

        return tag;
    }

    private static byte[] BigEndian(int value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }
}
