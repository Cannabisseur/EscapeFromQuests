using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace TarkovApp.App;

/// <summary>
/// A smaller copy of a picture file, as a JPEG made from its pixels alone: nothing else the file carries
/// (no metadata) goes into the copy. Only PNG and JPEG files are taken.
/// </summary>
internal static class SmallPicture
{
    /// <summary>The largest file that is read.</summary>
    public const int LargestFile = 40 * 1024 * 1024;

    private const uint LongestAccepted = 16000;
    private const long MostPixels = 64_000_000;

    public static async Task<byte[]> FromFileAsync(string path, int longestSide, CancellationToken cancellationToken)
    {
        var file = await ReadAsync(path, cancellationToken).ConfigureAwait(false);

        // by what the file holds, not by its name
        if (!file.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
            && !file.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            throw new ContractException("Only PNG and JPEG pictures can be added.");
        }

        try
        {
            using var memory = new MemoryStream(file);
            using var input = memory.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken).ConfigureAwait(false);
            if (decoder.PixelWidth > LongestAccepted || decoder.PixelHeight > LongestAccepted
                || (long)decoder.PixelWidth * decoder.PixelHeight > MostPixels)
            {
                throw new ContractException("The picture is too large.");
            }

            var scale = Math.Min(1.0, (double)longestSide / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
            var transform = new BitmapTransform
            {
                ScaledWidth = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale)),
                ScaledHeight = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale)),
                InterpolationMode = BitmapInterpolationMode.Fant,
            };
            var pixels = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Ignore,
                transform,
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.ColorManageToSRgb).AsTask(cancellationToken).ConfigureAwait(false);

            // a photo kept on its side comes out turned, its sides swapped
            var turned = decoder.OrientedPixelWidth != decoder.PixelWidth;
            using var output = new InMemoryRandomAccessStream();
            var quality = new BitmapPropertySet { { "ImageQuality", new BitmapTypedValue(0.85f, PropertyType.Single) } };
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, quality)
                .AsTask(cancellationToken).ConfigureAwait(false);
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Ignore,
                turned ? transform.ScaledHeight : transform.ScaledWidth,
                turned ? transform.ScaledWidth : transform.ScaledHeight,
                96,
                96,
                pixels.DetachPixelData());
            await encoder.FlushAsync().AsTask(cancellationToken).ConfigureAwait(false);

            var jpeg = new byte[output.Size];
            output.Seek(0);
            await output.AsStreamForRead().ReadExactlyAsync(jpeg, cancellationToken).ConfigureAwait(false);
            return jpeg;
        }
        catch (Exception e) when (e is not (OperationCanceledException or ContractException))
        {
            throw new ContractException("That file is not a picture that can be read.");
        }
    }

    // Read in one go, so that the file, which may be the game's, is never held open.
    private static async Task<byte[]> ReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > LargestFile)
            {
                throw new ContractException("The picture file is too large: 40 MB at most.");
            }

            var file = new byte[stream.Length];
            await stream.ReadExactlyAsync(file, cancellationToken).ConfigureAwait(false);
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new ContractException("The file could not be read.");
        }
    }
}
