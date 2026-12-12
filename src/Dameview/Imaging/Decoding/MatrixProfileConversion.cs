using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.Intrinsics;

namespace Dameview.Imaging.Decoding;

/// <param name="Curves">Linear light for each of the 256 levels of red, green and blue.</param>
/// <param name="IsSrgb">sRGB in all but name, so converting would change nothing.</param>
internal sealed record MatrixProfile(float[][] Curves, Matrix4x4 ToSrgb, bool IsSrgb);

/// <summary>
/// Converts pixels to sRGB from the simple kind of ICC profile that cameras and phones embed: a tone
/// curve per channel and a matrix to the profile's XYZ space. Profiles built on lookup tables are
/// left to the slower general conversion. Immutable, so one instance can serve any number of threads.
/// </summary>
internal sealed class MatrixProfileConversion
{
    private const int HeaderSize = 128;
    // Where the header names the space the pixels are in and the space the profile converts them through.
    private const int ColorSpaceOffset = 16;
    private const int ConnectionSpaceOffset = 20;
    // The tag list follows the header: a count, then a signature, offset and size for each tag.
    private const int TagEntriesOffset = HeaderSize + 4;
    private const int TagEntrySize = 12;
    // Every tag starts with its type's name and four reserved bytes.
    private const int TagDataStart = 8;
    // Curve tags hold a count or function number before their values.
    private const int CurveValuesStart = TagDataStart + 4;
    private const int Levels = 256;
    private const int OutputSteps = 4096;
    // Output index steps carry this many extra bits, so rounding happens once per channel.
    private const int FractionBits = 4;
    // Keeps three terms and the bias well inside an int, whatever a broken profile claims.
    private const int MaximumTerm = 1 << 24;
    private const int MaximumEncodeLength = 1 << 16;
    // Below this, splitting the rows across threads costs more than it saves.
    private const long ParallelPixels = 1_000_000;
    private const int MaximumThreads = 4;

    // sRGB's primaries adapted to D50, the white of the profile connection space.
    private static readonly Matrix4x4 SrgbToXyz = new(
        0.4360747f, 0.2225045f, 0.0139322f, 0,
        0.3850649f, 0.7168786f, 0.0971045f, 0,
        0.1430804f, 0.0606169f, 0.7141733f, 0,
        0, 0, 0, 1);

    private static readonly Matrix4x4 XyzToSrgb = Invert(SrgbToXyz);
    private static readonly byte[] SrgbEncode = CreateSrgbEncode();

    // Each input channel level's share of the red, green and blue output indexes: [input * Levels + level].
    private readonly Vector128<int>[] _terms;
    // Encodes an output index, extended past both ends so out-of-gamut colours clip without a branch.
    private readonly byte[] _encode;
    private readonly int _bias;

    private MatrixProfileConversion(Vector128<int>[] terms, byte[] encode, int bias)
    {
        _terms = terms;
        _encode = encode;
        _bias = bias;
    }

    /// <returns>Null when the profile isn't this simple kind.</returns>
    internal static MatrixProfile? TryParse(ReadOnlySpan<byte> profile)
    {
        if (profile.Length < TagEntriesOffset
            || !profile.Slice(ColorSpaceOffset, 4).SequenceEqual("RGB "u8)
            || !profile.Slice(ConnectionSpaceOffset, 4).SequenceEqual("XYZ "u8)
            // A profile may carry both, and then its lookup table is the one that counts.
            || TryFindTag(profile, "A2B0"u8, out _))
        {
            return null;
        }

        if (!TryReadXyz(profile, "rXYZ"u8, out Vector3 red)
            || !TryReadXyz(profile, "gXYZ"u8, out Vector3 green)
            || !TryReadXyz(profile, "bXYZ"u8, out Vector3 blue)
            || TryReadCurve(profile, "rTRC"u8) is not { } redCurve
            || TryReadCurve(profile, "gTRC"u8) is not { } greenCurve
            || TryReadCurve(profile, "bTRC"u8) is not { } blueCurve)
        {
            return null;
        }

        var toXyz = new Matrix4x4(
            red.X, red.Y, red.Z, 0,
            green.X, green.Y, green.Z, 0,
            blue.X, blue.Y, blue.Z, 0,
            0, 0, 0, 1);
        Matrix4x4 toSrgb = toXyz * XyzToSrgb;
        float[][] curves = [redCurve, greenCurve, blueCurve];
        return new MatrixProfile(curves, toSrgb, IsNearIdentity(toSrgb) && curves.All(EncodesBack));
    }

    /// <returns>Null when the profile's numbers are too far out of range to convert safely.</returns>
    internal static MatrixProfileConversion? TryCreate(MatrixProfile profile)
    {
        (float[][] curves, Matrix4x4 toSrgb, _) = profile;
        float[,] matrix =
        {
            { toSrgb.M11, toSrgb.M21, toSrgb.M31 },
            { toSrgb.M12, toSrgb.M22, toSrgb.M32 },
            { toSrgb.M13, toSrgb.M23, toSrgb.M33 },
        };
        var terms = new Vector128<int>[3 * Levels];
        Span<int> lowest = stackalloc int[3];
        Span<int> highest = stackalloc int[3];
        Span<int> share = stackalloc int[3];
        for (int input = 0; input < 3; input++)
        {
            Span<int> inputLowest = [int.MaxValue, int.MaxValue, int.MaxValue];
            Span<int> inputHighest = [int.MinValue, int.MinValue, int.MinValue];
            for (int level = 0; level < Levels; level++)
            {
                for (int output = 0; output < 3; output++)
                {
                    double value = curves[input][level] * (double)matrix[output, input] * (OutputSteps - 1) * (1 << FractionBits);
                    if (!double.IsFinite(value) || Math.Abs(value) > MaximumTerm)
                    {
                        return null;
                    }

                    share[output] = (int)Math.Round(value);
                    inputLowest[output] = Math.Min(inputLowest[output], share[output]);
                    inputHighest[output] = Math.Max(inputHighest[output], share[output]);
                }

                terms[(input * Levels) + level] = Vector128.Create(share[0], share[1], share[2], 0);
            }

            for (int output = 0; output < 3; output++)
            {
                lowest[output] += inputLowest[output];
                highest[output] += inputHighest[output];
            }
        }

        int low = Math.Min(0, Math.Min(lowest[0], Math.Min(lowest[1], lowest[2])));
        int high = Math.Max(highest[0], Math.Max(highest[1], highest[2]));
        int offset = -(low >> FractionBits);
        int length = (high >> FractionBits) + offset + 2;
        if (length > MaximumEncodeLength)
        {
            return null;
        }

        byte[] encode = new byte[length];
        for (int index = 0; index < encode.Length; index++)
        {
            encode[index] = SrgbEncode[Math.Clamp(index - offset, 0, OutputSteps - 1)];
        }

        // Rounds to the nearest index, then moves index zero to where it sits in the table.
        int bias = (1 << (FractionBits - 1)) + (offset << FractionBits);
        return new MatrixProfileConversion(terms, encode, bias);
    }

    /// <summary>Converts straight-alpha BGRA rows to sRGB and premultiplies them.</summary>
    internal unsafe void ConvertAndPremultiply(Span<byte> pixels, int width, int height, int stride)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(pixels.Length, ((height - 1) * (long)stride) + (width * 4L));
        fixed (byte* start = pixels)
        {
            nint address = (nint)start;
            int threads = (long)width * height < ParallelPixels
                ? 1
                : Math.Min(MaximumThreads, Math.Min(Environment.ProcessorCount, height));
            if (threads == 1)
            {
                ConvertRows(address, width, stride, 0, height);
                return;
            }

            Parallel.For(
                0,
                threads,
                new ParallelOptions { MaxDegreeOfParallelism = threads },
                band => ConvertRows(address, width, stride, height * band / threads, height * (band + 1) / threads));
        }
    }

    private unsafe void ConvertRows(nint start, int width, int stride, int firstRow, int endRow)
    {
        fixed (Vector128<int>* terms = _terms)
        fixed (byte* encode = _encode)
        {
            Vector128<int>* greenTerms = terms + Levels;
            Vector128<int>* blueTerms = terms + (2 * Levels);
            var bias = Vector128.Create(_bias);
            for (int y = firstRow; y < endRow; y++)
            {
                byte* pixel = (byte*)start + (y * (nint)stride);
                byte* end = pixel + (width * 4);
                for (; pixel < end; pixel += 4)
                {
                    var index = Vector128.ShiftRightArithmetic(
                        terms[pixel[2]] + greenTerms[pixel[1]] + blueTerms[pixel[0]] + bias,
                        FractionBits);
                    int red = encode[index.GetElement(0)];
                    int green = encode[index.GetElement(1)];
                    int blue = encode[index.GetElement(2)];
                    int alpha = pixel[3];
                    if (alpha != 255)
                    {
                        red = ((red * alpha) + 127) / 255;
                        green = ((green * alpha) + 127) / 255;
                        blue = ((blue * alpha) + 127) / 255;
                    }

                    pixel[0] = (byte)blue;
                    pixel[1] = (byte)green;
                    pixel[2] = (byte)red;
                }
            }
        }
    }

    private static bool TryFindTag(ReadOnlySpan<byte> profile, ReadOnlySpan<byte> signature, out ReadOnlySpan<byte> data)
    {
        data = default;
        uint count = BinaryPrimitives.ReadUInt32BigEndian(profile[HeaderSize..]);
        for (uint index = 0; index < count; index++)
        {
            long entry = TagEntriesOffset + (index * (long)TagEntrySize);
            if (entry + TagEntrySize > profile.Length)
            {
                return false;
            }

            ReadOnlySpan<byte> tag = profile.Slice((int)entry, TagEntrySize);
            if (!tag[..4].SequenceEqual(signature))
            {
                continue;
            }

            uint offset = BinaryPrimitives.ReadUInt32BigEndian(tag[4..]);
            uint size = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
            if ((ulong)offset + size > (ulong)profile.Length)
            {
                return false;
            }

            data = profile.Slice((int)offset, (int)size);
            return true;
        }

        return false;
    }

    private static bool TryReadXyz(ReadOnlySpan<byte> profile, ReadOnlySpan<byte> signature, out Vector3 value)
    {
        value = default;
        if (!TryFindTag(profile, signature, out ReadOnlySpan<byte> tag) || tag.Length < TagDataStart + 12 || !tag[..4].SequenceEqual("XYZ "u8))
        {
            return false;
        }

        value = new Vector3(ReadNumber(tag[TagDataStart..]), ReadNumber(tag[(TagDataStart + 4)..]), ReadNumber(tag[(TagDataStart + 8)..]));
        return true;
    }

    // Tabulated for each input level, giving linear light.
    private static float[]? TryReadCurve(ReadOnlySpan<byte> profile, ReadOnlySpan<byte> signature)
    {
        if (!TryFindTag(profile, signature, out ReadOnlySpan<byte> tag) || tag.Length < CurveValuesStart)
        {
            return null;
        }

        Func<float, float>? curve = tag[..4] switch
        {
            var type when type.SequenceEqual("curv"u8) => ReadSampledCurve(tag),
            var type when type.SequenceEqual("para"u8) => ReadParametricCurve(tag),
            _ => null,
        };
        if (curve is null)
        {
            return null;
        }

        float[] levels = new float[Levels];
        for (int level = 0; level < levels.Length; level++)
        {
            float value = curve(level / (float)(Levels - 1));
            levels[level] = float.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);
        }

        return levels;
    }

    private static Func<float, float>? ReadSampledCurve(ReadOnlySpan<byte> tag)
    {
        uint count = BinaryPrimitives.ReadUInt32BigEndian(tag[TagDataStart..]);
        if (count == 0)
        {
            return static x => x;
        }

        if (tag.Length < CurveValuesStart + (count * 2L))
        {
            return null;
        }

        if (count == 1)
        {
            float gamma = ReadGamma(tag[CurveValuesStart..]);
            return x => MathF.Pow(x, gamma);
        }

        float[] table = new float[count];
        for (int index = 0; index < table.Length; index++)
        {
            table[index] = ReadCurveSample(tag[(CurveValuesStart + (index * 2))..]);
        }

        return x =>
        {
            float position = x * (table.Length - 1);
            int below = Math.Min((int)position, table.Length - 2);
            float fraction = position - below;
            return table[below] + ((table[below + 1] - table[below]) * fraction);
        };
    }

    private static Func<float, float>? ReadParametricCurve(ReadOnlySpan<byte> tag)
    {
        int function = BinaryPrimitives.ReadUInt16BigEndian(tag[TagDataStart..]);
        int count = function switch
        {
            0 => 1,
            1 => 3,
            2 => 4,
            3 => 5,
            4 => 7,
            _ => 0,
        };
        if (count == 0 || tag.Length < CurveValuesStart + (count * 4))
        {
            return null;
        }

        float[] p = new float[7];
        for (int index = 0; index < count; index++)
        {
            p[index] = ReadNumber(tag[(CurveValuesStart + (index * 4))..]);
        }

        (float g, float a, float b, float c, float d, float e, float f) = (p[0], p[1], p[2], p[3], p[4], p[5], p[6]);
        return function switch
        {
            0 => x => MathF.Pow(x, g),
            1 => x => x >= -b / a ? MathF.Pow((a * x) + b, g) : 0,
            2 => x => x >= -b / a ? MathF.Pow((a * x) + b, g) + c : c,
            3 => x => x >= d ? MathF.Pow((a * x) + b, g) : c * x,
            _ => x => x >= d ? MathF.Pow((a * x) + b, g) + e : (c * x) + f,
        };
    }

    // ICC stores numbers as whole numbers scaled up by a fixed power of two.
    private static float ReadNumber(ReadOnlySpan<byte> value) => BinaryPrimitives.ReadInt32BigEndian(value) / 65536.0f;

    private static float ReadGamma(ReadOnlySpan<byte> value) => BinaryPrimitives.ReadUInt16BigEndian(value) / 256.0f;

    // Spans 0 to 1 over the whole 16-bit range.
    private static float ReadCurveSample(ReadOnlySpan<byte> value) => BinaryPrimitives.ReadUInt16BigEndian(value) / 65535.0f;

    private static bool IsNearIdentity(Matrix4x4 matrix)
    {
        const float tolerance = 0.002f;
        Matrix4x4 difference = matrix - Matrix4x4.Identity;
        return MathF.Abs(difference.M11) < tolerance && MathF.Abs(difference.M12) < tolerance && MathF.Abs(difference.M13) < tolerance
            && MathF.Abs(difference.M21) < tolerance && MathF.Abs(difference.M22) < tolerance && MathF.Abs(difference.M23) < tolerance
            && MathF.Abs(difference.M31) < tolerance && MathF.Abs(difference.M32) < tolerance && MathF.Abs(difference.M33) < tolerance;
    }

    private static bool EncodesBack(float[] levels)
    {
        for (int level = 0; level < levels.Length; level++)
        {
            if (Math.Abs(SrgbEncode[(int)MathF.Round(levels[level] * (OutputSteps - 1))] - level) > 1)
            {
                return false;
            }
        }

        return true;
    }

    private static byte[] CreateSrgbEncode()
    {
        byte[] encode = new byte[OutputSteps];
        for (int index = 0; index < encode.Length; index++)
        {
            double linear = index / (double)(OutputSteps - 1);
            double encoded = linear <= 0.0031308 ? linear * 12.92 : (1.055 * Math.Pow(linear, 1 / 2.4)) - 0.055;
            encode[index] = (byte)Math.Round(encoded * 255);
        }

        return encode;
    }

    private static Matrix4x4 Invert(Matrix4x4 matrix)
    {
        Matrix4x4.Invert(matrix, out Matrix4x4 inverse);
        return inverse;
    }
}
