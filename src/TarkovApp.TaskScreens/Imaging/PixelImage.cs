using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;

namespace TarkovApp.TaskScreens;

internal readonly record struct Rgb(int R, int G, int B)
{
    public double Luminance => (0.299 * R) + (0.587 * G) + (0.114 * B);

    /// <summary>The brightest channel: low only for what is nearly black.</summary>
    public int Max => Math.Max(R, Math.Max(G, B));

    public int Difference(Rgb other) => Math.Abs(R - other.R) + Math.Abs(G - other.G) + Math.Abs(B - other.B);
}

/// <summary>A picture as BGRA bytes, four to a pixel, rows from the top without padding.</summary>
internal sealed class PixelImage
{
    /// <summary>No game draws a picture larger than this; bigger files are not decoded.</summary>
    private const int LargestSide = 16000;

    public PixelImage(int width, int height, byte[] bgra)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNotEqual(bgra.Length, checked(width * height * 4));
        Width = width;
        Height = height;
        Bgra = bgra;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Bgra { get; }

    /// <summary>The colour at a point; points outside the picture give the nearest edge.</summary>
    public Rgb this[int x, int y]
    {
        get
        {
            var at = ((Math.Clamp(y, 0, Height - 1) * Width) + Math.Clamp(x, 0, Width - 1)) * 4;
            return new Rgb(Bgra[at + 2], Bgra[at + 1], Bgra[at]);
        }
    }

    public static async Task<PixelImage> LoadAsync(string path, CancellationToken cancellationToken)
    {
        // Read in one go, so that the game's file is never held open.
        byte[] file;
        await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            file = new byte[stream.Length];
            await stream.ReadExactlyAsync(file, cancellationToken);
        }

        try
        {
            using var memory = new MemoryStream(file);
            using var random = memory.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(random).AsTask(cancellationToken);
            if (decoder.PixelWidth > LargestSide || decoder.PixelHeight > LargestSide)
            {
                throw new InvalidDataException("The picture is too large.");
            }

            var pixels = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Ignore,
                new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage).AsTask(cancellationToken);
            return new PixelImage((int)decoder.PixelWidth, (int)decoder.PixelHeight, pixels.DetachPixelData());
        }
        catch (Exception e) when (e is not (OperationCanceledException or InvalidDataException))
        {
            throw new InvalidDataException("Not a readable picture.", e);
        }
    }

    public SoftwareBitmap ToSoftwareBitmap() =>
        SoftwareBitmap.CreateCopyFromBuffer(Bgra.AsBuffer(), BitmapPixelFormat.Bgra8, Width, Height, BitmapAlphaMode.Ignore);

    public static PixelImage Blank(int width, int height, byte level)
    {
        var bytes = new byte[checked(width * height * 4)];
        Array.Fill(bytes, level);
        return new PixelImage(width, height, bytes);
    }

    /// <summary>
    /// Draws an area of this picture into another, enlarged or reduced, with smooth sampling.
    /// </summary>
    public void DrawInto(PixelImage target, int sourceX, int sourceY, int width, int height, int targetX, int targetY, double zoom, bool invert)
    {
        var drawnWidth = (int)(width * zoom);
        var drawnHeight = (int)(height * zoom);
        for (var y = 0; y < drawnHeight && targetY + y < target.Height; y++)
        {
            var fromY = sourceY + Math.Clamp(((y + 0.5) / zoom) - 0.5, 0, height - 1);
            var y0 = (int)fromY;
            var fy = fromY - y0;
            for (var x = 0; x < drawnWidth && targetX + x < target.Width; x++)
            {
                var fromX = sourceX + Math.Clamp(((x + 0.5) / zoom) - 0.5, 0, width - 1);
                var x0 = (int)fromX;
                var fx = fromX - x0;
                Rgb a = this[x0, y0], b = this[x0 + 1, y0], c = this[x0, y0 + 1], d = this[x0 + 1, y0 + 1];
                var at = (((targetY + y) * target.Width) + targetX + x) * 4;
                target.Bgra[at] = Mix(a.B, b.B, c.B, d.B);
                target.Bgra[at + 1] = Mix(a.G, b.G, c.G, d.G);
                target.Bgra[at + 2] = Mix(a.R, b.R, c.R, d.R);
                target.Bgra[at + 3] = 255;

                byte Mix(int p00, int p10, int p01, int p11)
                {
                    var value = (((p00 * (1 - fx)) + (p10 * fx)) * (1 - fy)) + (((p01 * (1 - fx)) + (p11 * fx)) * fy);
                    return (byte)Math.Clamp(Math.Round(invert ? 255 - value : value), 0, 255);
                }
            }
        }
    }
}
