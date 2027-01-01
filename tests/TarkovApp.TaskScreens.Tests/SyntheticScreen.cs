using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace TarkovApp.TaskScreens.Tests;

internal sealed record DrawnObjective(string Text, bool Ticked)
{
    /// <summary>The bar is dark blue when done; a test can make it disagree with the tick.</summary>
    public bool BlueBar { get; init; } = Ticked;

    /// <summary>A test can leave out the bar itself, as if the reader failed to see it.</summary>
    public bool Bar { get; init; } = true;
}

/// <param name="Progress">Filled share of the bar, 0 to 1; null draws no bar.</param>
internal sealed record DrawnRow(string Name, string Location, double? Progress)
{
    public bool Selected { get; init; }

    public string Status { get; init; } = "active!";

    /// <summary>Something dark lies across the upper part of the row.</summary>
    public bool Torn { get; init; }

    /// <summary>A word of the opened quest's description that falls into the middle of the Status column.</summary>
    public string? Remark { get; init; }

    /// <summary>Shown under the row when it is selected.</summary>
    public IReadOnlyList<DrawnObjective> Objectives { get; init; } = [];
}

/// <summary>A made-up Tasks screen, laid out like the game's at 2560x1440 and scaled to other sizes.</summary>
internal sealed class SyntheticScreen
{
    private const int ListTop = 187;
    private const int ListBottom = 1394;
    private const int RowPitch = 137;
    private const int RowHeight = 134;
    private const int PanelHeight = 560;

    public int Width { get; init; } = 2560;

    public int Height { get; init; } = 1440;

    /// <summary>How far the list is scrolled, in pixels at 2560x1440.</summary>
    public int Scroll { get; init; }

    public IReadOnlyList<DrawnRow> Rows { get; init; } = [];

    public IReadOnlyList<string> Headers { get; init; } = ["Trader", "Type", "Class", "Task", "Location", "Status", "Progress"];

    private static readonly Dictionary<string, int> HeaderCentres = new()
    {
        ["Trader"] = 121, ["Type"] = 232, ["Class"] = 306, ["Task"] = 697,
        ["Location"] = 1121, ["Status"] = 1323, ["Progress"] = 1557,
    };

    public PixelImage Render()
    {
        using var bitmap = Draw();
        return Pixels(bitmap);
    }

    public Bitmap Draw()
    {
        var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.FromArgb(3, 3, 3));

        // The interface is as high as the picture and centred in it.
        var scale = Height / 1440f;
        g.TranslateTransform((Width - (2560 * scale)) / 2, 0);
        g.ScaleTransform(scale, scale);

        var y = ListTop - Scroll;
        foreach (var row in Rows)
        {
            DrawRow(g, row, y);
            y += RowPitch;
            if (row.Selected)
            {
                DrawPanel(g, row, y);
                y += PanelHeight;
            }
        }

        // The header and the bottom bar lie over the list.
        Fill(g, Color.FromArgb(12, 12, 12), 18, 132, 1676, ListTop - 132);
        foreach (var header in Headers)
        {
            Text(g, header, 23, Color.FromArgb(197, 196, 180), HeaderCentres[header], 163, centred: true);
        }

        Fill(g, Color.FromArgb(3, 3, 3), 0, ListBottom, 2560, 1440 - ListBottom);
        foreach (var (label, x) in new[] { ("MAIN MENU", 120), ("CHARACTER", 1150), ("TRADERS", 1330), ("HANDBOOK", 1870) })
        {
            Fill(g, Color.FromArgb(22, 22, 22), x - 85, 1400, 170, 38);
            Text(g, label, 20, Color.FromArgb(197, 196, 180), x, 1419, centred: true);
        }

        return bitmap;
    }

    public static PixelImage Pixels(Bitmap bitmap)
    {
        var area = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var bytes = new byte[bitmap.Width * bitmap.Height * 4];
            for (var row = 0; row < bitmap.Height; row++)
            {
                Marshal.Copy(data.Scan0 + (row * data.Stride), bytes, row * bitmap.Width * 4, bitmap.Width * 4);
            }

            return new PixelImage(bitmap.Width, bitmap.Height, bytes);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static void DrawRow(Graphics g, DrawnRow row, int y)
    {
        var cell = row.Selected ? Color.FromArgb(139, 138, 127) : Color.FromArgb(30, 30, 30);
        foreach (var (left, right) in new[] { (27, 56), (60, 191), (195, 266), (270, 342), (346, 1019), (1023, 1219), (1423, 1681) })
        {
            Fill(g, cell, left, y, right - left, RowHeight);
        }

        Fill(g, Color.FromArgb(39, 30, 17), 1223, y, 196, RowHeight);
        Fill(g, Color.FromArgb(120, 90, 70), 68, y + 8, 116, 118);
        Text(g, "III", 20, Color.Gainsboro, 306, y + 66, centred: true);

        var ink = row.Selected ? Color.FromArgb(20, 20, 20) : Color.FromArgb(197, 196, 180);
        Text(g, row.Name, 24, ink, 362, y + 66, centred: false);
        Text(g, row.Location, 24, row.Selected ? ink : Color.FromArgb(182, 193, 199), 1121, y + 66, centred: true);
        Text(g, row.Status, 24, Color.FromArgb(231, 141, 25), 1321, y + 66, centred: true);

        if (row.Torn)
        {
            Fill(g, Color.FromArgb(3, 3, 3), 27, y + 30, 1654, 8);
        }

        if (row.Progress is not { } progress)
        {
            return;
        }

        Text(g, $"{(int)(progress * 100)}%", 28, ink, 1553, y + 47, centred: true);
        g.SmoothingMode = SmoothingMode.None;
        Fill(g, row.Selected ? Color.FromArgb(55, 58, 55) : Color.FromArgb(48, 51, 48), 1439, y + 80, 229, 20);
        Fill(g, row.Selected ? Color.FromArgb(23, 24, 23) : Color.FromArgb(12, 13, 12), 1440, y + 81, 227, 18);
        Fill(g, row.Selected ? Color.FromArgb(27, 27, 25) : Color.FromArgb(6, 6, 6), 1441, y + 83, 225, 14);
        Fill(g, Color.FromArgb(85, 89, 90), 1441, y + 83, (float)Math.Round(progress * 225), 14);
        g.SmoothingMode = SmoothingMode.AntiAlias;
    }

    private static void DrawPanel(Graphics g, DrawnRow row, int y)
    {
        Fill(g, Color.FromArgb(2, 2, 2), 62, y, 1619, PanelHeight - 3);
        Fill(g, Color.FromArgb(90, 100, 110), 73, y + 12, 424, 240);
        var body = Color.FromArgb(182, 193, 199);
        Text(g, "So, I keep my word. Here is what I need you to do next, and do not be slow about it.", 22, body, 517, y + 25, centred: false);
        Text(g, "Go there, look around, and come back in one piece. You will get more when it is done.", 22, body, 517, y + 49, centred: false);
        if (row.Remark is { } remark)
        {
            using var small = Font(22, FontStyle.Regular);
            using var spaced = new StringFormat(StringFormat.GenericTypographic);
            spaced.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
            float Measure(string text) => g.MeasureString(text, small, PointF.Empty, spaced).Width;
            const string before = "Do not come and tell me you ";
            var start = HeaderCentres["Status"] - (Measure(remark) / 2) - Measure(before);
            Text(g, $"{before}{remark} me again.", 22, body, start, y + 97, centred: false);
        }

        Text(g, "Objective(s)", 24, body, 100, y + 287, centred: false);

        var top = y + 307;
        foreach (var objective in row.Objectives)
        {
            if (objective.Bar)
            {
                Fill(g, objective.BlueBar ? Color.FromArgb(17, 29, 36) : Color.FromArgb(42, 44, 46), 73, top, 1598, 66);
            }
            using var font = Font(25, FontStyle.Bold);
            var width = g.MeasureString(objective.Text, font, PointF.Empty, StringFormat.GenericTypographic).Width;
            Text(g, objective.Text, 25, body, 872, top + 33, centred: true, bold: true);
            var iconX = 872 - (width / 2) - 40;
            using var pen = new Pen(body, 4);
            g.DrawEllipse(pen, iconX - 6, top + 22, 15, 15);
            g.DrawLine(pen, iconX - 4, top + 36, iconX - 12, top + 46);
            if (objective.Ticked)
            {
                using var tick = new Pen(Color.FromArgb(84, 193, 255), 6);
                var x = 872 + (width / 2) + 24;
                g.DrawLines(tick, new[] { new PointF(x, top + 33), new PointF(x + 9, top + 42), new PointF(x + 27, top + 24) });
            }

            top += 74;
        }

        Text(g, "Rewards", 24, body, 100, top + 36, centred: false);
    }

    private static void Fill(Graphics g, Color colour, float x, float y, float width, float height)
    {
        using var brush = new SolidBrush(colour);
        g.FillRectangle(brush, x, y, width, height);
    }

    private static Font Font(float size, FontStyle style) => new("Bahnschrift", size, style, GraphicsUnit.Pixel);

    private static void Text(Graphics g, string text, float size, Color colour, float x, float middle, bool centred, bool bold = false)
    {
        using var font = Font(size, bold ? FontStyle.Bold : FontStyle.Regular);
        using var brush = new SolidBrush(colour);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = centred ? StringAlignment.Center : StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
        };
        g.DrawString(text, font, brush, new PointF(x, middle), format);
    }
}
