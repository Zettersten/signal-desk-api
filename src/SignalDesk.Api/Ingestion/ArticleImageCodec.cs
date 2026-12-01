using SkiaSharp;

namespace SignalDesk.Api.Ingestion;

public static class ArticleImageCodec
{
    // Decode (not just header sniff), resize, and re-encode one still frame. Never serve source bytes or metadata directly.
    public static byte[]? Normalize(FetchedAsset asset)
    {
        if (asset.Bytes.Length is 0 or > 4_000_000 || !asset.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return null;
        using var data = SKData.CreateCopy(asset.Bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp)) return null;
        var info = codec.Info;
        if (info.Width < 160 || info.Height < 90 || (long)info.Width * info.Height > 16_000_000 || info.Width > 5L * info.Height) return null;
        using var bitmap = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success) return null;
        var scale = Math.Min(1, 1280d / Math.Max(info.Width, info.Height));
        using var surface = SKSurface.Create(new SKImageInfo((int)(info.Width * scale), (int)(info.Height * scale)));
        if (surface is null) return null;
        surface.Canvas.Clear(SKColors.White);
        using var source = SKImage.FromBitmap(bitmap);
        surface.Canvas.DrawImage(source, new SKRect(0, 0, surface.Canvas.DeviceClipBounds.Width, surface.Canvas.DeviceClipBounds.Height), new SKSamplingOptions(SKFilterMode.Linear));
        using var output = surface.Snapshot();
        using var encoded = output.Encode(SKEncodedImageFormat.Jpeg, 82);
        return encoded?.ToArray();
    }
}
