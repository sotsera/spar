namespace Spar.Sdk.Tasks.Icons;

/// <summary>An image as 8-bit RGBA pixels, row by row, with straight (not premultiplied) alpha.</summary>
internal sealed class RgbaImage
{
    public RgbaImage(int width, int height, byte[] pixels)
    {
        if (pixels.Length != width * height * 4)
        {
            throw new ArgumentException($"{width}×{height} RGBA needs {width * height * 4} bytes, not {pixels.Length}.", nameof(pixels));
        }

        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Pixels { get; }
}

/// <summary>A PNG file that cannot be read, with the reason in words a project's owner can act on.</summary>
internal sealed class PngFormatException(string message) : Exception(message);
