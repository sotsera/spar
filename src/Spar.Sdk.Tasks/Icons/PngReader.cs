using System.Buffers.Binary;
using System.IO.Compression;

namespace Spar.Sdk.Tasks.Icons;

/// <summary>
/// Reads a PNG file (W3C, Portable Network Graphics, third edition) into RGBA: every colour type and bit depth, palettes
/// with their transparency, and interlaced images. Colour profiles and gamma chunks are not applied: an icon's pixels are
/// taken as sRGB, as Windows and the Linux desktops show them.
/// </summary>
internal static class PngReader
{
    /// <summary>The longest side read: 4,096 px is 64 MiB as RGBA, far more than an icon needs.</summary>
    public const int MaxSide = 4096;

    /// <summary>Adam7's seven passes: the first column and row, and the steps between them.</summary>
    private static readonly (int X, int Y, int StepX, int StepY)[] Passes =
        [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    public static RgbaImage Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < Signature.Length || !file[..Signature.Length].SequenceEqual(Signature))
        {
            throw new PngFormatException("it is not a PNG file (it does not start with PNG's signature)");
        }

        Header? header = null;
        byte[]? palette = null;
        byte[]? transparency = null;
        using var compressed = new MemoryStream();
        var position = Signature.Length;
        while (true)
        {
            var chunk = NextChunk(file, ref position);
            if (header is null && chunk.Type != "IHDR")
            {
                throw new PngFormatException($"its first chunk is {chunk.Type}, not IHDR");
            }

            if (chunk.Type == "IEND")
            {
                break;
            }

            switch (chunk.Type)
            {
                case "IHDR":
                    header = ReadHeader(chunk.Data);
                    break;
                case "PLTE":
                    palette = chunk.Data.ToArray();
                    break;
                case "tRNS":
                    transparency = chunk.Data.ToArray();
                    break;
                case "IDAT":
                    compressed.Write(chunk.Data);
                    break;
                default:
                    // A lower-case first letter marks an ancillary chunk, which a reader may skip; any other it must know.
                    if (char.IsUpper(chunk.Type[0]))
                    {
                        throw new PngFormatException($"it has a critical chunk this reader does not know, {chunk.Type}");
                    }

                    break;
            }
        }

        var image = header!.Value;
        if (image.ColorType == 3 && (palette is null || palette.Length == 0 || palette.Length % 3 != 0))
        {
            throw new PngFormatException("it is a palette image without a valid palette (PLTE)");
        }

        var raw = Inflate(compressed, image);
        return ToRgba(image, raw, palette, transparency);
    }

    private static Chunk NextChunk(ReadOnlySpan<byte> file, ref int position)
    {
        if (file.Length - position < 12)
        {
            throw new PngFormatException("it ends before its IEND chunk");
        }

        var length = BinaryPrimitives.ReadUInt32BigEndian(file[position..]);
        if (length > int.MaxValue || length > file.Length - position - 12)
        {
            throw new PngFormatException("a chunk's length runs past the end of the file");
        }

        var typeAndData = file.Slice(position + 4, 4 + (int)length);
        var stored = BinaryPrimitives.ReadUInt32BigEndian(file[(position + 8 + (int)length)..]);
        var type = System.Text.Encoding.ASCII.GetString(typeAndData[..4]);
        if (Crc32.Compute(typeAndData) != stored)
        {
            throw new PngFormatException($"its {type} chunk is damaged (its CRC does not match)");
        }

        position += 12 + (int)length;
        return new Chunk(type, typeAndData[4..]);
    }

    private static Header ReadHeader(ReadOnlySpan<byte> data)
    {
        if (data.Length != 13)
        {
            throw new PngFormatException("its IHDR chunk is not 13 bytes long");
        }

        var width = BinaryPrimitives.ReadUInt32BigEndian(data);
        var height = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
        var header = new Header((int)Math.Min(width, int.MaxValue), (int)Math.Min(height, int.MaxValue), data[8], data[9], data[12] == 1);
        if (width == 0 || height == 0)
        {
            throw new PngFormatException("its width or height is zero");
        }

        if (width > MaxSide || height > MaxSide)
        {
            throw new PngFormatException($"it is {width}×{height} px; the longest side read is {MaxSide} px");
        }

        var depthAllowed = header.ColorType switch
        {
            0 => header.BitDepth is 1 or 2 or 4 or 8 or 16,
            3 => header.BitDepth is 1 or 2 or 4 or 8,
            2 or 4 or 6 => header.BitDepth is 8 or 16,
            _ => false,
        };
        if (!depthAllowed)
        {
            throw new PngFormatException($"its colour type {header.ColorType} with bit depth {header.BitDepth} is not a valid PNG combination");
        }

        if (data[10] != 0 || data[11] != 0 || data[12] > 1)
        {
            throw new PngFormatException("its compression, filter or interlace method is not one PNG defines");
        }

        return header;
    }

    /// <summary>The image data inflated and unfiltered, pass by pass: each pass's rows as whole bytes, without filter bytes.</summary>
    private static byte[][] Inflate(MemoryStream compressed, Header image)
    {
        var passes = PassSizes(image);
        var filtered = new byte[passes.Sum(p => p.Height == 0 || p.Width == 0 ? 0 : p.Height * (1 + Stride(image, p.Width)))];
        compressed.Position = 0;
        try
        {
            using var zlib = new ZLibStream(compressed, CompressionMode.Decompress, leaveOpen: true);
            zlib.ReadExactly(filtered);
        }
        catch (EndOfStreamException)
        {
            throw new PngFormatException("its image data is shorter than its size needs");
        }
        catch (InvalidDataException)
        {
            throw new PngFormatException("its image data is not valid compressed data");
        }

        var result = new byte[passes.Length][];
        var offset = 0;
        for (var pass = 0; pass < passes.Length; pass++)
        {
            var (width, height) = passes[pass];
            if (width == 0 || height == 0)
            {
                result[pass] = [];
                continue;
            }

            var stride = Stride(image, width);
            result[pass] = Unfilter(filtered.AsSpan(offset, height * (1 + stride)), height, stride, BytesPerPixel(image));
            offset += height * (1 + stride);
        }

        return result;
    }

    private static (int Width, int Height)[] PassSizes(Header image)
    {
        if (!image.Interlaced)
        {
            return [(image.Width, image.Height)];
        }

        return Passes
            .Select(p => (Width: Count(image.Width, p.X, p.StepX), Height: Count(image.Height, p.Y, p.StepY)))
            .ToArray();

        static int Count(int size, int start, int step) => size <= start ? 0 : (size - start + step - 1) / step;
    }

    private static byte[] Unfilter(ReadOnlySpan<byte> filtered, int height, int stride, int bytesPerPixel)
    {
        var rows = new byte[height * stride];
        for (var y = 0; y < height; y++)
        {
            var filter = filtered[y * (1 + stride)];
            var source = filtered.Slice(y * (1 + stride) + 1, stride);
            var row = rows.AsSpan(y * stride, stride);
            var above = y == 0 ? default : rows.AsSpan((y - 1) * stride, stride);
            for (var i = 0; i < stride; i++)
            {
                var left = i >= bytesPerPixel ? row[i - bytesPerPixel] : 0;
                var up = y > 0 ? above[i] : 0;
                var upLeft = y > 0 && i >= bytesPerPixel ? above[i - bytesPerPixel] : 0;
                var predicted = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Paeth(left, up, upLeft),
                    _ => throw new PngFormatException($"row {y} has filter type {filter}, which PNG does not define"),
                };
                row[i] = (byte)(source[i] + predicted);
            }
        }

        return rows;
    }

    internal static int Paeth(int left, int up, int upLeft)
    {
        var estimate = left + up - upLeft;
        var toLeft = Math.Abs(estimate - left);
        var toUp = Math.Abs(estimate - up);
        var toUpLeft = Math.Abs(estimate - upLeft);
        if (toLeft <= toUp && toLeft <= toUpLeft)
        {
            return left;
        }

        return toUp <= toUpLeft ? up : upLeft;
    }

    private static RgbaImage ToRgba(Header image, byte[][] passes, byte[]? palette, byte[]? transparency)
    {
        var pixels = new byte[image.Width * image.Height * 4];
        var layout = image.Interlaced ? Passes : [(0, 0, 1, 1)];
        var sizes = PassSizes(image);
        for (var pass = 0; pass < passes.Length; pass++)
        {
            var (width, height) = sizes[pass];
            var stride = Stride(image, width);
            var (startX, startY, stepX, stepY) = layout[pass];
            for (var y = 0; y < height; y++)
            {
                var row = passes[pass].AsSpan(y * stride, stride);
                for (var x = 0; x < width; x++)
                {
                    var target = ((startY + y * stepY) * image.Width + startX + x * stepX) * 4;
                    WritePixel(image, row, x, palette, transparency, pixels.AsSpan(target, 4));
                }
            }
        }

        return new RgbaImage(image.Width, image.Height, pixels);
    }

    private static void WritePixel(Header image, ReadOnlySpan<byte> row, int x, byte[]? palette, byte[]? transparency, Span<byte> rgba)
    {
        var depth = image.BitDepth;
        var first = x * Channels(image.ColorType);
        switch (image.ColorType)
        {
            case 0:
            {
                var gray = ReadSample(row, first, depth);
                var clear = transparency is { Length: >= 2 } && gray == (BinaryPrimitives.ReadUInt16BigEndian(transparency) & Max(depth));
                rgba[0] = rgba[1] = rgba[2] = Scale(gray, depth);
                rgba[3] = clear ? (byte)0 : (byte)255;
                break;
            }

            case 2:
            {
                var red = ReadSample(row, first, depth);
                var green = ReadSample(row, first + 1, depth);
                var blue = ReadSample(row, first + 2, depth);
                var clear = transparency is { Length: >= 6 }
                    && red == BinaryPrimitives.ReadUInt16BigEndian(transparency)
                    && green == BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(2))
                    && blue == BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(4));
                rgba[0] = Scale(red, depth);
                rgba[1] = Scale(green, depth);
                rgba[2] = Scale(blue, depth);
                rgba[3] = clear ? (byte)0 : (byte)255;
                break;
            }

            case 3:
            {
                var index = ReadSample(row, first, depth);
                if (index * 3 >= palette!.Length)
                {
                    throw new PngFormatException($"a pixel names palette entry {index}, past the palette's {palette.Length / 3} entries");
                }

                rgba[0] = palette[index * 3];
                rgba[1] = palette[index * 3 + 1];
                rgba[2] = palette[index * 3 + 2];
                rgba[3] = transparency is not null && index < transparency.Length ? transparency[index] : (byte)255;
                break;
            }

            case 4:
                rgba[0] = rgba[1] = rgba[2] = Scale(ReadSample(row, first, depth), depth);
                rgba[3] = Scale(ReadSample(row, first + 1, depth), depth);
                break;

            default:
                for (var channel = 0; channel < 4; channel++)
                {
                    rgba[channel] = Scale(ReadSample(row, first + channel, depth), depth);
                }

                break;
        }
    }

    /// <summary>The sample at an index along a row: 16-bit samples are big-endian, smaller ones packed from the high bit.</summary>
    private static int ReadSample(ReadOnlySpan<byte> row, int index, int bitDepth)
    {
        if (bitDepth == 16)
        {
            return BinaryPrimitives.ReadUInt16BigEndian(row[(index * 2)..]);
        }

        if (bitDepth == 8)
        {
            return row[index];
        }

        var bit = index * bitDepth;
        var shift = 8 - bitDepth - bit % 8;
        return (row[bit / 8] >> shift) & Max(bitDepth);
    }

    private static byte Scale(int value, int bitDepth) => bitDepth switch
    {
        8 => (byte)value,
        16 => (byte)((value * 255 + 32767) / 65535),
        _ => (byte)(value * 255 / Max(bitDepth)),
    };

    private static int Max(int bitDepth) => (1 << bitDepth) - 1;

    private static int Channels(int colorType) => colorType switch
    {
        2 => 3,
        4 => 2,
        6 => 4,
        _ => 1,
    };

    private static int Stride(Header image, int width) => (width * Channels(image.ColorType) * image.BitDepth + 7) / 8;

    /// <summary>The byte distance a filter looks back: one whole pixel, or one byte when pixels are smaller.</summary>
    private static int BytesPerPixel(Header image) => Math.Max(1, Channels(image.ColorType) * image.BitDepth / 8);

    private readonly record struct Header(int Width, int Height, byte BitDepth, byte ColorType, bool Interlaced);

    private readonly ref struct Chunk(string type, ReadOnlySpan<byte> data)
    {
        public string Type { get; } = type;

        public ReadOnlySpan<byte> Data { get; } = data;
    }
}
