using System.Buffers.Binary;
using System.IO.Compression;
using Microsoft.Build.Framework;
using Spar.Sdk.Tasks.Icons;

namespace Spar.Sdk.Tasks.Tests;

/// <summary>
/// The app's icon (decision "M4a's decide-first questions", item 2): the PNG reader against files written here sample by
/// sample, for every colour type, bit depth and interlacing; the writer read back; the scaler; the icon file's layout;
/// and the SparAppIcon task's checks (SPAR131), its write only on change, and the 256 px PNG it makes for Linux.
/// </summary>
public sealed class AppIconTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("spar-icon-");

    public void Dispose() => _folder.Delete(recursive: true);

    public static TheoryData<int, int, bool> Formats() => new()
    {
        { 0, 1, false }, { 0, 2, false }, { 0, 4, false }, { 0, 8, false }, { 0, 16, false },
        { 2, 8, false }, { 2, 16, false }, { 3, 1, false }, { 3, 2, false }, { 3, 4, false }, { 3, 8, false },
        { 4, 8, false }, { 4, 16, false }, { 6, 8, false }, { 6, 16, false },
        { 0, 1, true }, { 0, 16, true }, { 2, 8, true }, { 3, 4, true }, { 4, 16, true }, { 6, 8, true },
    };

    [Theory]
    [MemberData(nameof(Formats))]
    public void Every_colour_type_and_bit_depth_reads_as_its_samples(int colorType, int bitDepth, bool interlaced)
    {
        // 13×11 reaches every Adam7 pass, with rows that end inside a byte at the small depths.
        const int width = 13;
        const int height = 11;
        var max = (1 << bitDepth) - 1;
        var channels = colorType switch { 2 => 3, 4 => 2, 6 => 4, _ => 1 };
        int Sample(int x, int y, int channel) => (x * 7 + y * 13 + channel * 29) * 2_654_435 % (max + 1);
        byte[]? palette = colorType == 3 ? [.. Enumerable.Range(0, (max + 1) * 3).Select(i => (byte)(i * 37 % 256))] : null;
        byte[]? transparency = colorType == 3 ? [.. Enumerable.Range(0, max + 1).Select(i => (byte)(255 - i * 11 % 256))] : null;

        var file = TestPng.Write(width, height, colorType, bitDepth, interlaced, Sample, palette, transparency);
        var image = PngReader.Read(file);

        Assert.Equal(width, image.Width);
        Assert.Equal(height, image.Height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var expected = Expected(colorType, bitDepth, x, y, Sample, palette, transparency);
                var actual = image.Pixels.AsSpan((y * width + x) * 4, 4).ToArray();
                Assert.True(expected.SequenceEqual(actual), $"({x},{y}): expected {string.Join(",", expected)}, read {string.Join(",", actual)}");
            }
        }
    }

    [Fact]
    public void A_grey_or_colour_key_in_tRNS_makes_only_that_value_transparent()
    {
        var grey = TestPng.Write(2, 1, 0, 8, false, (x, _, _) => x == 0 ? 40 : 41, null, [0, 40]);
        var colour = TestPng.Write(2, 1, 2, 8, false, (x, _, c) => x == 0 ? 10 * (c + 1) : 99, null, [0, 10, 0, 20, 0, 30]);

        Assert.Equal([40, 40, 40, 0, 41, 41, 41, 255], PngReader.Read(grey).Pixels);
        Assert.Equal([10, 20, 30, 0, 99, 99, 99, 255], PngReader.Read(colour).Pixels);
    }

    [Fact]
    public void Paeth_picks_the_neighbour_nearest_the_estimate()
    {
        Assert.Equal(15, PngReader.Paeth(10, 20, 15));
        Assert.Equal(20, PngReader.Paeth(10, 20, 5));
        Assert.Equal(10, PngReader.Paeth(10, 20, 30));
        Assert.Equal(7, PngReader.Paeth(7, 7, 7));
        Assert.Equal(50, PngReader.Paeth(100, 50, 100));
    }

    [Fact]
    public void What_the_writer_writes_reads_back_pixel_for_pixel()
    {
        var random = new Random(7);
        var pixels = new byte[37 * 23 * 4];
        random.NextBytes(pixels);
        for (var i = 0; i < pixels.Length / 2; i++)
        {
            pixels[i] = (byte)(i / 9 % 256);
        }

        var image = new RgbaImage(37, 23, pixels);
        var written = PngWriter.Write(image);

        Assert.Equal(pixels, PngReader.Read(written).Pixels);
        Assert.Equal(written, PngWriter.Write(image));
    }

    [Theory]
    [InlineData("not a png", "does not start with PNG's signature")]
    [InlineData("damaged", "CRC does not match")]
    [InlineData("short", "shorter than its size needs")]
    [InlineData("huge", "the longest side read is 4096 px")]
    public void A_broken_file_is_refused_with_its_reason(string kind, string reason)
    {
        var good = TestPng.Write(4, 4, 6, 8, false, (x, y, c) => x + y + c, null, null);
        byte[] file = kind switch
        {
            "not a png" => [1, 2, 3, 4, 5, 6, 7, 8, 9],
            "damaged" => Damaged(good),
            "short" => TestPng.Write(4, 4, 6, 8, false, (x, y, c) => x + y + c, null, null, truncateData: true),
            _ => TestPng.Header(5000, 1),
        };

        var exception = Assert.Throws<PngFormatException>(() => PngReader.Read(file));
        Assert.Contains(reason, exception.Message);
    }

    [Fact]
    public void Shrinking_averages_in_linear_light_and_keeps_colour_at_transparent_edges()
    {
        // Black and white stripes average to sRGB 188, not 128; a red pixel beside a clear one stays red, half covered.
        var stripes = Image(2, 2, (x, _) => x == 0 ? [0, 0, 0, 255] : [255, 255, 255, 255]);
        var edge = Image(2, 2, (x, _) => x == 0 ? [255, 0, 0, 255] : [0, 0, 0, 0]);

        var grey = ImageScaler.Shrink(stripes, 1, 1).Pixels;
        var red = ImageScaler.Shrink(edge, 1, 1).Pixels;

        Assert.InRange(grey[0], 187, 189);
        Assert.Equal(grey[0], grey[1]);
        Assert.Equal(255, grey[3]);
        Assert.Equal([255, 0, 0, 128], red);
    }

    [Fact]
    public void Shrinking_by_a_fraction_keeps_a_flat_colour_flat()
    {
        var flat = Image(300, 300, (_, _) => [30, 120, 200, 255]);

        var shrunk = ImageScaler.Shrink(flat, 256, 256);

        Assert.All(shrunk.Pixels.Chunk(4), pixel => Assert.Equal([30, 120, 200, 255], pixel));
    }

    [Fact]
    public void The_icon_file_holds_each_size_as_a_bitmap_and_256_px_as_a_png()
    {
        var source = Image(512, 512, (x, y) => x < 256 ? [200, 40, 40, 255] : [0, 0, 0, 0]);

        var icon = IconFile.Make(source);

        var count = BinaryPrimitives.ReadUInt16LittleEndian(icon.AsSpan(4));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(icon));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(icon.AsSpan(2)));
        Assert.Equal(IconFile.Sizes.Length, count);
        for (var i = 0; i < count; i++)
        {
            var entry = icon.AsSpan(6 + i * 16, 16);
            var size = entry[0] == 0 ? 256 : entry[0];
            var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            var image = icon.AsSpan((int)BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]), length);
            Assert.Equal(IconFile.Sizes[i], size);
            Assert.Equal(32, BinaryPrimitives.ReadUInt16LittleEndian(entry[6..]));

            if (size == 256)
            {
                var png = PngReader.Read(image);
                Assert.Equal(256, png.Width);
                Assert.Equal([200, 40, 40, 255], png.Pixels.AsSpan(0, 4).ToArray());
                Assert.Equal(image.ToArray(), IconFile.LargestPng(icon));
                continue;
            }

            Assert.Equal(40, BinaryPrimitives.ReadInt32LittleEndian(image));
            Assert.Equal(size, BinaryPrimitives.ReadInt32LittleEndian(image[4..]));
            Assert.Equal(size * 2, BinaryPrimitives.ReadInt32LittleEndian(image[8..]));
            var maskStride = (size + 31) / 32 * 4;
            Assert.Equal(40 + size * size * 4 + maskStride * size, length);

            // The bottom row first: its first pixel is opaque red in BGRA, its last is clear and set in the mask.
            Assert.Equal([40, 40, 200, 255], image.Slice(40, 4).ToArray());
            var mask = image[(40 + size * size * 4)..];
            Assert.Equal(0, mask[0] & 0x80);
            Assert.NotEqual(0, mask[(size - 1) / 8] & (0x80 >> ((size - 1) % 8)));
        }
    }

    [Fact]
    public void The_task_writes_the_icon_once_and_leaves_it_alone_while_it_is_the_same()
    {
        var png = Save("icon.png", PngWriter.Write(Image(256, 256, (x, y) => [(byte)x, (byte)y, 90, 255])));
        var target = Path.Combine(_folder.FullName, "obj", "app.ico");

        var first = Run(png, target);
        var written = File.GetLastWriteTimeUtc(target);
        File.SetLastWriteTimeUtc(target, written.AddMinutes(-5));
        var second = Run(png, target);

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.Equal(written.AddMinutes(-5), File.GetLastWriteTimeUtc(target));
        Assert.Equal(IconFile.Make(PngReader.Read(File.ReadAllBytes(png))), File.ReadAllBytes(target));
    }

    [Fact]
    public void For_linux_the_task_also_writes_a_256_px_png_once()
    {
        var png = Save("icon.png", PngWriter.Write(Image(512, 512, (x, y) => [(byte)x, (byte)y, 90, 255])));
        var target = Path.Combine(_folder.FullName, "obj", "app.ico");
        var linux = Path.Combine(_folder.FullName, "obj", "app-icon-256.png");

        var first = Run(png, target, linux);
        File.SetLastWriteTimeUtc(linux, File.GetLastWriteTimeUtc(linux).AddMinutes(-5));
        var before = File.GetLastWriteTimeUtc(linux);
        var second = Run(png, target, linux);

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.Equal(before, File.GetLastWriteTimeUtc(linux));
        var written = PngReader.Read(File.ReadAllBytes(linux));
        Assert.Equal((256, 256), (written.Width, written.Height));
        Assert.Equal(ImageScaler.Shrink(PngReader.Read(File.ReadAllBytes(png)), 256, 256).Pixels, written.Pixels);
    }

    [Fact]
    public void Without_a_linux_target_the_task_writes_no_png()
    {
        var png = Save("icon.png", PngWriter.Write(Image(256, 256, (_, _) => [1, 2, 3, 255])));
        var target = Path.Combine(_folder.FullName, "obj", "app.ico");

        Assert.True(Run(png, target).Succeeded);

        Assert.Equal(["app.ico"], Directory.GetFiles(Path.GetDirectoryName(target)!).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("missing.png", "is not in the project")]
    [InlineData("icon.jpg", "is not a .png file")]
    [InlineData("wide.png", "is 300×256 px; the app's icon must be square")]
    [InlineData("small.png", "is 128×128 px; the app's icon must be at least 256×256 px")]
    [InlineData("broken.png", "cannot be read: it is not a PNG file")]
    public void The_task_refuses_an_icon_it_cannot_use_with_SPAR131(string name, string reason)
    {
        Save("icon.jpg", [0xFF, 0xD8, 0xFF]);
        Save("wide.png", PngWriter.Write(Image(300, 256, (_, _) => [1, 2, 3, 255])));
        Save("small.png", PngWriter.Write(Image(128, 128, (_, _) => [1, 2, 3, 255])));
        Save("broken.png", [1, 2, 3]);
        var target = Path.Combine(_folder.FullName, "obj", "app.ico");

        var result = Run(Path.Combine(_folder.FullName, name), target);

        Assert.False(result.Succeeded);
        var error = Assert.Single(result.Errors);
        Assert.Equal("SPAR131", error.Code);
        Assert.Contains(reason, error.Message);
        Assert.False(File.Exists(target));
    }

    private static byte[] Expected(int colorType, int bitDepth, int x, int y, Func<int, int, int, int> sample, byte[]? palette, byte[]? transparency)
    {
        byte Scale(int value) => bitDepth switch
        {
            16 => (byte)Math.Round(value * 255.0 / 65535),
            _ => (byte)(value * 255 / ((1 << bitDepth) - 1)),
        };

        switch (colorType)
        {
            case 0:
                var grey = Scale(sample(x, y, 0));
                return [grey, grey, grey, 255];
            case 2:
                return [Scale(sample(x, y, 0)), Scale(sample(x, y, 1)), Scale(sample(x, y, 2)), 255];
            case 3:
                var index = sample(x, y, 0);
                return [palette![index * 3], palette[index * 3 + 1], palette[index * 3 + 2], transparency![index]];
            case 4:
                var value = Scale(sample(x, y, 0));
                return [value, value, value, Scale(sample(x, y, 1))];
            default:
                return [Scale(sample(x, y, 0)), Scale(sample(x, y, 1)), Scale(sample(x, y, 2)), Scale(sample(x, y, 3))];
        }
    }

    private static byte[] Damaged(byte[] file)
    {
        var copy = (byte[])file.Clone();
        copy[20] ^= 0x01;
        return copy;
    }

    private static RgbaImage Image(int width, int height, Func<int, int, byte[]> pixel)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                pixel(x, y).CopyTo(pixels, (y * width + x) * 4);
            }
        }

        return new RgbaImage(width, height, pixels);
    }

    private string Save(string name, byte[] bytes)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static (bool Succeeded, List<BuildErrorEventArgs> Errors) Run(string icon, string target, string png = "")
    {
        var engine = new RecordingEngine();
        var task = new SparAppIcon { BuildEngine = engine, Icon = icon, IconFile = target, PngFile = png };
        var succeeded = task.Execute();
        return (succeeded, engine.Errors);
    }

    /// <summary>Writes a PNG sample by sample with filter type 0, independently of the reader and writer under test.</summary>
    private static class TestPng
    {
        private static readonly (int X, int Y, int StepX, int StepY)[] Passes =
            [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

        public static byte[] Write(
            int width,
            int height,
            int colorType,
            int bitDepth,
            bool interlaced,
            Func<int, int, int, int> sample,
            byte[]? palette,
            byte[]? transparency,
            bool truncateData = false)
        {
            var channels = colorType switch { 2 => 3, 4 => 2, 6 => 4, _ => 1 };
            var raw = new MemoryStream();
            foreach (var (startX, startY, stepX, stepY) in interlaced ? Passes : [(0, 0, 1, 1)])
            {
                var columns = Enumerable.Range(0, width).Where(x => x >= startX && (x - startX) % stepX == 0).ToArray();
                var rows = Enumerable.Range(0, height).Where(y => y >= startY && (y - startY) % stepY == 0).ToArray();
                if (columns.Length == 0)
                {
                    continue;
                }

                foreach (var y in rows)
                {
                    raw.WriteByte(0);
                    var row = new List<byte>();
                    var accumulator = 0;
                    var filled = 0;
                    foreach (var x in columns)
                    {
                        for (var channel = 0; channel < channels; channel++)
                        {
                            var value = sample(x, y, channel);
                            if (bitDepth == 16)
                            {
                                row.Add((byte)(value >> 8));
                                row.Add((byte)value);
                                continue;
                            }

                            accumulator = (accumulator << bitDepth) | value;
                            filled += bitDepth;
                            if (filled == 8)
                            {
                                row.Add((byte)accumulator);
                                accumulator = 0;
                                filled = 0;
                            }
                        }
                    }

                    if (filled > 0)
                    {
                        row.Add((byte)(accumulator << (8 - filled)));
                    }

                    raw.Write(row.ToArray());
                }
            }

            var data = raw.ToArray();
            if (truncateData)
            {
                data = data[..(data.Length / 2)];
            }

            var output = new MemoryStream();
            output.Write(Header(width, height, (byte)bitDepth, (byte)colorType, interlaced));
            if (palette is not null)
            {
                Chunk(output, "PLTE", palette);
            }

            if (transparency is not null)
            {
                Chunk(output, "tRNS", transparency);
            }

            var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            {
                zlib.Write(data);
            }

            Chunk(output, "IDAT", compressed.ToArray());
            Chunk(output, "IEND", []);
            return output.ToArray();
        }

        /// <summary>The signature and an IHDR chunk, nothing after.</summary>
        public static byte[] Header(int width, int height, byte bitDepth = 8, byte colorType = 6, bool interlaced = false)
        {
            var output = new MemoryStream();
            output.Write([137, 80, 78, 71, 13, 10, 26, 10]);
            var header = new byte[13];
            BinaryPrimitives.WriteUInt32BigEndian(header, (uint)width);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)height);
            header[8] = bitDepth;
            header[9] = colorType;
            header[12] = interlaced ? (byte)1 : (byte)0;
            Chunk(output, "IHDR", header);
            return output.ToArray();
        }

        private static void Chunk(Stream output, string type, byte[] data)
        {
            var length = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
            output.Write(length);
            byte[] typeAndData = [.. System.Text.Encoding.ASCII.GetBytes(type), .. data];
            output.Write(typeAndData);
            var crc = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(crc, Crc(typeAndData));
            output.Write(crc);
        }

        /// <summary>CRC-32 bit by bit, as the PNG specification's sample code computes it.</summary>
        private static uint Crc(byte[] bytes)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var value in bytes)
            {
                crc ^= value;
                for (var bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
                }
            }

            return crc ^ 0xFFFFFFFFu;
        }
    }
}
