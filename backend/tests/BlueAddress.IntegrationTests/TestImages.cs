using SkiaSharp;

namespace BlueAddress.IntegrationTests;

public static class TestImages
{
    /// <summary>Small valid JPEG for photo uploads.</summary>
    public static byte[] Jpeg(int w = 64, int h = 48)
    {
        using var bmp = new SKBitmap(w, h);
        using (var c = new SKCanvas(bmp)) c.Clear(SKColors.SteelBlue);
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(SKEncodedImageFormat.Jpeg, 80).ToArray();
    }
}
