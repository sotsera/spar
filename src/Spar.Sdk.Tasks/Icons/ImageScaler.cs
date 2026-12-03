namespace Spar.Sdk.Tasks.Icons;

/// <summary>
/// Makes an image smaller by averaging the source area under each target pixel. The average is taken in linear light
/// with premultiplied alpha, so edges against transparency keep their colour and thin lines keep their weight; sRGB
/// values averaged as they are come out too dark.
/// </summary>
internal static class ImageScaler
{
    private static readonly float[] ToLinear = MakeLinearTable();

    public static RgbaImage Shrink(RgbaImage source, int width, int height)
    {
        if (width > source.Width || height > source.Height)
        {
            throw new ArgumentException($"{source.Width}×{source.Height} cannot shrink to {width}×{height}.");
        }

        if (width == source.Width && height == source.Height)
        {
            return new RgbaImage(width, height, (byte[])source.Pixels.Clone());
        }

        var linear = Premultiplied(source);
        var across = Weights(source.Width, width);
        var down = Weights(source.Height, height);

        // Across first: each source row to the target width; then down each column to the target height.
        var narrowed = new float[source.Height * width * 4];
        for (var y = 0; y < source.Height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                Accumulate(linear, (y * source.Width) * 4, 4, across[x], narrowed.AsSpan((y * width + x) * 4, 4));
            }
        }

        var shrunk = new float[height * width * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                Accumulate(narrowed, x * 4, width * 4, down[y], shrunk.AsSpan((y * width + x) * 4, 4));
            }
        }

        return ToImage(shrunk, width, height);
    }

    /// <summary>Adds the weighted source pixels to one target pixel: <paramref name="step"/> floats from one to the next.</summary>
    private static void Accumulate(float[] source, int start, int step, Weight[] weights, Span<float> target)
    {
        foreach (var weight in weights)
        {
            var at = start + weight.Index * step;
            for (var channel = 0; channel < 4; channel++)
            {
                target[channel] += source[at + channel] * weight.Share;
            }
        }
    }

    /// <summary>For each target position, the source positions it covers and the share of each (summing to one).</summary>
    private static Weight[][] Weights(int sourceSize, int targetSize)
    {
        var scale = (double)sourceSize / targetSize;
        var weights = new Weight[targetSize][];
        for (var target = 0; target < targetSize; target++)
        {
            var start = target * scale;
            var end = (target + 1) * scale;
            var list = new List<Weight>();
            for (var index = (int)Math.Floor(start); index < Math.Min(sourceSize, (int)Math.Ceiling(end)); index++)
            {
                var covered = Math.Min(end, index + 1) - Math.Max(start, index);
                if (covered > 0)
                {
                    list.Add(new Weight(index, (float)(covered / scale)));
                }
            }

            weights[target] = [.. list];
        }

        return weights;
    }

    private static float[] Premultiplied(RgbaImage image)
    {
        var pixels = image.Pixels;
        var result = new float[pixels.Length];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3] / 255f;
            result[i] = ToLinear[pixels[i]] * alpha;
            result[i + 1] = ToLinear[pixels[i + 1]] * alpha;
            result[i + 2] = ToLinear[pixels[i + 2]] * alpha;
            result[i + 3] = alpha;
        }

        return result;
    }

    private static RgbaImage ToImage(float[] values, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < values.Length; i += 4)
        {
            var alpha = Math.Clamp(values[i + 3], 0f, 1f);
            pixels[i + 3] = (byte)MathF.Round(alpha * 255f);
            if (pixels[i + 3] == 0)
            {
                continue;
            }

            for (var channel = 0; channel < 3; channel++)
            {
                pixels[i + channel] = ToSrgb(values[i + channel] / alpha);
            }
        }

        return new RgbaImage(width, height, pixels);
    }

    private static byte ToSrgb(float linear)
    {
        var value = Math.Clamp(linear, 0f, 1f);
        var encoded = value <= 0.0031308f ? value * 12.92f : 1.055f * MathF.Pow(value, 1f / 2.4f) - 0.055f;
        return (byte)MathF.Round(encoded * 255f);
    }

    private static float[] MakeLinearTable()
    {
        var table = new float[256];
        for (var i = 0; i < 256; i++)
        {
            var value = i / 255f;
            table[i] = value <= 0.04045f ? value / 12.92f : MathF.Pow((value + 0.055f) / 1.055f, 2.4f);
        }

        return table;
    }

    private readonly record struct Weight(int Index, float Share);
}
