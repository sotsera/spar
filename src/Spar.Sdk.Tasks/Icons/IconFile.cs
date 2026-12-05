using System.Buffers.Binary;

namespace Spar.Sdk.Tasks.Icons;

/// <summary>
/// The app's icon as a Windows <c>.ico</c> file, which the compiler embeds as the executable's icon
/// (<c>ApplicationIcon</c>). Learn's Win32 guidance ("Icons", Design basics) asks for 32-bit images with only the
/// 256 px one compressed: the smaller sizes are 32-bit bitmaps with their mask, the 256 px one a PNG.
/// </summary>
internal static class IconFile
{
    /// <summary>
    /// The sizes: the Win32 guidance's 16, 24, 32, 48, 64 and 256 px, with 20, 40 and 96 for the small and large icons at
    /// 125 %, 250 % and 300 % scale, and 128 for the shell's large views; Windows picks the nearest and scales the rest.
    /// </summary>
    public static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];

    /// <summary>The least size the app's PNG may have: the largest size an icon file holds.</summary>
    public const int MinimumSource = 256;

    private const int HeaderSize = 6;
    private const int EntrySize = 16;
    private const int BitmapHeaderSize = 40;

    public static byte[] Make(RgbaImage source)
    {
        var images = Sizes.Select(size => Encode(ImageScaler.Shrink(source, size, size))).ToArray();

        var offset = HeaderSize + EntrySize * images.Length;
        var file = new byte[offset + images.Sum(image => image.Length)];
        var span = file.AsSpan();

        BinaryPrimitives.WriteUInt16LittleEndian(span[2..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], (ushort)images.Length);
        for (var i = 0; i < images.Length; i++)
        {
            var entry = span.Slice(HeaderSize + i * EntrySize, EntrySize);

            // A size of 256 does not fit the byte, which reads 0 for it.
            entry[0] = (byte)(Sizes[i] % 256);
            entry[1] = (byte)(Sizes[i] % 256);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[4..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[6..], 32);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], (uint)images[i].Length);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[12..], (uint)offset);

            images[i].CopyTo(span[offset..]);
            offset += images[i].Length;
        }

        return file;
    }

    /// <summary>
    /// The 256 px image of an icon file <see cref="Make"/> wrote, which is a PNG: what Windows shows beside the app's
    /// notifications. Null when the file has none, or is not one Spar made.
    /// </summary>
    public static byte[]? LargestPng(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeaderSize || BinaryPrimitives.ReadUInt16LittleEndian(file[2..]) != 1)
        {
            return null;
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(file[4..]);
        for (var i = 0; i < count && HeaderSize + (i + 1) * EntrySize <= file.Length; i++)
        {
            var entry = file.Slice(HeaderSize + i * EntrySize, EntrySize);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            if (entry[0] != 0 || offset > (uint)file.Length || length > (uint)file.Length - offset)
            {
                continue;
            }

            var image = file.Slice((int)offset, (int)length);
            if (image.StartsWith(PngWriter.Signature))
            {
                return image.ToArray();
            }
        }

        return null;
    }

    private static byte[] Encode(RgbaImage image) => image.Width >= 256 ? PngWriter.Write(image) : Bitmap(image);

    /// <summary>
    /// A 32-bit icon bitmap: a <c>BITMAPINFOHEADER</c> whose height counts the colour rows and the mask's, the BGRA rows
    /// bottom up, then the 1-bit mask (set where the pixel is fully transparent), its rows padded to 32 bits.
    /// </summary>
    private static byte[] Bitmap(RgbaImage image)
    {
        var colorSize = image.Width * image.Height * 4;
        var maskStride = (image.Width + 31) / 32 * 4;
        var maskSize = maskStride * image.Height;
        var bitmap = new byte[BitmapHeaderSize + colorSize + maskSize];
        var span = bitmap.AsSpan();

        BinaryPrimitives.WriteUInt32LittleEndian(span, BitmapHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], image.Width);
        BinaryPrimitives.WriteInt32LittleEndian(span[8..], image.Height * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[14..], 32);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], (uint)(colorSize + maskSize));

        var colors = span.Slice(BitmapHeaderSize, colorSize);
        var mask = span.Slice(BitmapHeaderSize + colorSize, maskSize);
        for (var y = 0; y < image.Height; y++)
        {
            var row = image.Height - 1 - y;
            for (var x = 0; x < image.Width; x++)
            {
                var from = (y * image.Width + x) * 4;
                var to = (row * image.Width + x) * 4;
                colors[to] = image.Pixels[from + 2];
                colors[to + 1] = image.Pixels[from + 1];
                colors[to + 2] = image.Pixels[from];
                colors[to + 3] = image.Pixels[from + 3];
                if (image.Pixels[from + 3] == 0)
                {
                    mask[row * maskStride + x / 8] |= (byte)(0x80 >> (x % 8));
                }
            }
        }

        return bitmap;
    }
}
