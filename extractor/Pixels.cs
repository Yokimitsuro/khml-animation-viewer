using System.Numerics;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Textures;
using SkiaSharp;

namespace KhmlExtract;

/// <summary>Plain RGBA pixels. Never premultiplied: alpha may hold data unrelated to opacity.</summary>
public sealed class Pixels
{
    private static readonly ExportOptions Options = new(textureFormat: ETextureFormat.Png);

    private static readonly float[] ToLinear = Enumerable.Range(0, 256).Select(i => i / 255f)
        .Select(c => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f)).ToArray();

    private readonly int _width, _height;
    private readonly byte[] _rgba;

    private Pixels(int width, int height, byte[] rgba) => (_width, _height, _rgba) = (width, height, rgba);

    public static Pixels? From(UTexture2D texture)
    {
        if (TextureDecoder.Decode(texture, Options) is not { } decoded) return null;
        return FromPng(TextureEncoder.Encode(decoded, Options, out _));
    }

    public static Pixels FromPng(ReadOnlySpan<byte> png)
    {
        using var data = SKData.CreateCopy(png);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("unreadable texture");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var rgba = new byte[info.BytesSize];
        SKCodecResult result;
        unsafe { fixed (byte* p = rgba) result = codec.GetPixels(info, (nint)p); }
        if (result != SKCodecResult.Success) throw new InvalidDataException($"unreadable texture ({result})");
        return new Pixels(info.Width, info.Height, rgba);
    }

    public unsafe byte[] ToPng()
    {
        fixed (byte* p = _rgba)
        {
            using var pixmap = new SKPixmap(new SKImageInfo(_width, _height, SKColorType.Rgba8888, SKAlphaType.Unpremul), (nint)p);
            using var data = pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, 4));
            return data.ToArray();
        }
    }

    /// <summary>Multiply by one colour, in linear light.</summary>
    public void Tint(Vector3 colour) => Multiply((_, _) => colour);

    /// <summary>Multiply by the colour the mask's channels select; unmasked areas stay as they are.</summary>
    public void Tint(Pixels mask, Vector3 r, Vector3 g, Vector3 b) => Multiply((x, y) =>
    {
        var m = (y * mask._height / _height * mask._width + x * mask._width / _width) * 4;
        float wr = mask._rgba[m] / 255f, wg = mask._rgba[m + 1] / 255f, wb = mask._rgba[m + 2] / 255f;
        return r * wr + g * wg + b * wb + new Vector3(Math.Clamp(1 - wr - wg - wb, 0, 1));
    });

    private void Multiply(Func<int, int, Vector3> colourAt)
    {
        for (int y = 0, i = 0; y < _height; y++)
            for (var x = 0; x < _width; x++, i += 4)
            {
                var colour = colourAt(x, y);
                for (var c = 0; c < 3; c++) _rgba[i + c] = ToSrgb(ToLinear[_rgba[i + c]] * colour[c]);
            }
    }

    private static byte ToSrgb(float v)
    {
        v = Math.Clamp(v, 0, 1);
        v = v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - 0.055f;
        return (byte)(v * 255 + 0.5f);
    }
}
