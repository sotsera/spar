using System.Buffers.Binary;
using System.IO.Compression;

namespace Spar.Sdk.Tasks.Icons;

/// <summary>
/// Writes RGBA as an 8-bit RGBA PNG with no ancillary chunks, so the same pixels always give the same bytes. Each row
/// takes the filter whose output has the smallest sum of absolute values, the heuristic the PNG specification suggests.
/// </summary>
internal static class PngWriter
{
    internal static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    public static byte[] Write(RgbaImage image)
    {
        var stride = image.Width * 4;
        var filtered = new byte[image.Height * (1 + stride)];
        var candidate = new byte[stride];
        for (var y = 0; y < image.Height; y++)
        {
            var row = image.Pixels.AsSpan(y * stride, stride);
            var above = y == 0 ? default : image.Pixels.AsSpan((y - 1) * stride, stride);
            var target = filtered.AsSpan(y * (1 + stride), 1 + stride);
            var best = long.MaxValue;
            for (byte filter = 0; filter <= 4; filter++)
            {
                var cost = Filter(filter, row, above, candidate);
                if (cost < best)
                {
                    best = cost;
                    target[0] = filter;
                    candidate.CopyTo(target[1..]);
                }
            }
        }

        using var output = new MemoryStream();
        output.Write(Signature);

        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)image.Width);
        BinaryPrimitives.WriteUInt32BigEndian(header[4..], (uint)image.Height);
        header[8] = 8;
        header[9] = 6;
        WriteChunk(output, "IHDR", header);

        WriteChunk(output, "IDAT", Deflate(filtered));
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    /// <summary>Applies one filter to a row and returns the sum of its output bytes read as signed values.</summary>
    private static long Filter(byte filter, ReadOnlySpan<byte> row, ReadOnlySpan<byte> above, Span<byte> output)
    {
        const int bytesPerPixel = 4;
        long cost = 0;
        for (var i = 0; i < row.Length; i++)
        {
            var left = i >= bytesPerPixel ? row[i - bytesPerPixel] : 0;
            var up = above.IsEmpty ? 0 : above[i];
            var upLeft = !above.IsEmpty && i >= bytesPerPixel ? above[i - bytesPerPixel] : 0;
            var predicted = filter switch
            {
                0 => 0,
                1 => left,
                2 => up,
                3 => (left + up) / 2,
                _ => PngReader.Paeth(left, up, upLeft),
            };
            var value = (byte)(row[i] - predicted);
            output[i] = value;
            cost += value < 128 ? value : 256 - value;
        }

        return cost;
    }

    private static byte[] Deflate(byte[] data)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return compressed.ToArray();
    }

    private static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        output.Write(length);

        var typeAndData = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type, typeAndData);
        data.CopyTo(typeAndData.AsSpan(4));
        output.Write(typeAndData);

        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32.Compute(typeAndData));
        output.Write(crc);
    }
}

/// <summary>PNG's CRC-32 (ISO 3309, polynomial 0xEDB88320), over a chunk's type and data.</summary>
internal static class Crc32
{
    private static readonly uint[] Table = MakeTable();

    public static uint Compute(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in bytes)
        {
            crc = Table[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] MakeTable()
    {
        var table = new uint[256];
        for (var n = 0u; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
