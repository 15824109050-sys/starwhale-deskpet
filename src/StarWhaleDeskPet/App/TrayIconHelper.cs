using System.Drawing;
using System.Runtime.InteropServices;
using SkiaSharp;
using StarWhaleDeskPet.Core;

namespace StarWhaleDeskPet.App;

public static class TrayIconHelper
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint hIcon);

    public static Icon CreateTrayIcon(string assetsRoot, PetCharacterId character = PetCharacterId.Whale)
    {
        try
        {
            string folder = character == PetCharacterId.Whale ? "whale" : "astra";
            string candidate = Path.Combine(assetsRoot, folder, "normal.png");
            if (!File.Exists(candidate))
            {
                candidate = Path.Combine(assetsRoot, "whale", "normal.png");
            }

            if (File.Exists(candidate))
            {
                using var skImg = SKImage.FromEncodedData(candidate);
                if (skImg is not null)
                {
                    using var bmp = new SKBitmap(32, 32, SKColorType.Bgra8888, SKAlphaType.Premul);
                    using (var canvas = new SKCanvas(bmp))
                    {
                        canvas.Clear(SKColors.Transparent);
                        var bgCol = character == PetCharacterId.Whale
                            ? new SKColor(42, 74, 142, 235)
                            : new SKColor(78, 52, 148, 235);
                        using var bg = new SKPaint { IsAntialias = true, Color = bgCol };
                        canvas.DrawCircle(16, 16, 15, bg);
                        canvas.DrawImage(skImg, new SKRect(2, 2, 30, 30), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    }

                    using var encoded = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100);
                    using var ms = new MemoryStream(encoded.ToArray());
                    using var gdiBmp = new Bitmap(ms);
                    nint hIcon = gdiBmp.GetHicon();
                    try
                    {
                        using var temp = Icon.FromHandle(hIcon);
                        return (Icon)temp.Clone();
                    }
                    finally
                    {
                        DestroyIcon(hIcon);
                    }
                }
            }
        }
        catch
        {
        }

        return (Icon)SystemIcons.Application.Clone();
    }
}
