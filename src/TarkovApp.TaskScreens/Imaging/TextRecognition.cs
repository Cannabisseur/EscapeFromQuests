using Windows.Globalization;
using Windows.Media.Ocr;

namespace TarkovApp.TaskScreens;

/// <summary>A recognised word and its box, in the pixels of the picture it came from.</summary>
internal readonly record struct Word(string Text, double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double CenterX => X + (Width / 2);

    public double CenterY => Y + (Height / 2);

    public bool CentredIn(double left, double top, double right, double bottom) =>
        CenterX >= left && CenterX <= right && CenterY >= top && CenterY <= bottom;

    /// <summary>The words as text: line by line from the top, each line from the left.</summary>
    public static string Join(IEnumerable<Word> words) => string.Join(' ', Lines(words));

    /// <summary>The text of each line, from the top.</summary>
    public static IEnumerable<string> Lines(IEnumerable<Word> words)
    {
        var lines = new List<List<Word>>();
        foreach (var word in words.OrderBy(w => w.CenterY))
        {
            var line = lines.LastOrDefault();
            if (line is null || word.CenterY - line.Average(w => w.CenterY) > 0.8 * line.Max(w => w.Height))
            {
                lines.Add(line = []);
            }

            line.Add(word);
        }

        return lines.Select(line => string.Join(' ', line.OrderBy(w => w.X).Select(w => w.Text)));
    }
}

/// <summary>Windows' own text recognition. Everything stays on the PC.</summary>
internal static class TextRecognition
{
    public static int LargestSide => (int)OcrEngine.MaxImageDimension;

    public static async Task<IReadOnlyList<Word>> ReadAsync(PixelImage image, CancellationToken cancellationToken)
    {
        var engine = OcrEngine.TryCreateFromLanguage(new Language("en-US"))
            ?? OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("Windows has no text recognition language installed.");

        var zoom = 1.0;
        if (Math.Max(image.Width, image.Height) > LargestSide)
        {
            zoom = (double)LargestSide / Math.Max(image.Width, image.Height);
            var smaller = PixelImage.Blank((int)(image.Width * zoom), (int)(image.Height * zoom), 0);
            image.DrawInto(smaller, 0, 0, image.Width, image.Height, 0, 0, zoom, invert: false);
            image = smaller;
        }

        using var bitmap = image.ToSoftwareBitmap();
        var result = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken);
        return result.Lines
            .SelectMany(line => line.Words)
            .Select(w => new Word(
                w.Text,
                w.BoundingRect.X / zoom,
                w.BoundingRect.Y / zoom,
                w.BoundingRect.Width / zoom,
                w.BoundingRect.Height / zoom))
            .ToList();
    }
}
