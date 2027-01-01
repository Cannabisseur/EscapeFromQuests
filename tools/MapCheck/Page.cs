using System.Globalization;
using System.Net;
using System.Text;
using TarkovApp.Data;

namespace MapCheck;

/// <summary>The HTML page. Every text in it comes from downloaded data, so all of it is encoded.</summary>
internal sealed class Page(string title)
{
    private readonly StringBuilder _body = new();

    public static string Encode(string? text) => WebUtility.HtmlEncode(text ?? "");

    public static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    public void Add(string html) => _body.AppendLine(html);

    public void Save(string path) => File.WriteAllText(path, $$"""
        <!DOCTYPE html>
        <html lang="en"><head><meta charset="utf-8"><title>{{Encode(title)}}</title>
        <style>
          body { margin: 0; background: #16181a; color: #ddd; font: 14px/1.4 "Segoe UI", sans-serif; }
          h1, h2, p, table { margin: 8px 12px; }
          svg.map { display: block; width: calc(100vw - 24px); height: calc(100vh - 24px); margin: 12px; background: #000; }
          svg.map text { font-weight: 600; paint-order: stroke; stroke: #000; stroke-linejoin: round; fill: #fff; }
          td, th { border-bottom: 1px solid #333; padding: 2px 8px; text-align: left; vertical-align: top; }
        </style></head><body>
        {{_body}}
        </body></html>
        """);

    /// <summary>One pin, at image coordinates. <paramref name="unit"/> is a hundredth of the image's longer side.</summary>
    public static string Marker(Pin pin, double x, double y, double unit, Name? name)
    {
        var colour = pin.Kind switch
        {
            "extract" => pin.Faction switch { "pmc" => "#35c759", "scav" => "#ff9f0a", _ => "#32ade6" },
            "transit" => "#bf5af2",
            "key" => "#ffd60a",
            "boss" => "#ff6482",
            _ => "#ff3b30",
        };
        var size = unit * 0.55;
        var shape = pin.Kind switch
        {
            "extract" => $"<rect x='{Number(x - size)}' y='{Number(y - size)}' width='{Number(2 * size)}' height='{Number(2 * size)}'",
            "transit" => $"<path d='M {Number(x)} {Number(y - (1.3 * size))} l {Number(1.3 * size)} {Number(1.3 * size)} l {Number(-1.3 * size)} {Number(1.3 * size)} l {Number(-1.3 * size)} {Number(-1.3 * size)} z'",
            _ => $"<circle cx='{Number(x)}' cy='{Number(y)}' r='{Number(size)}'",
        };
        var tip = Encode(pin.Title + (pin.Subtitle is null ? "" : " - " + pin.Subtitle));
        // A pin of another floor is faded and unnamed.
        var html = $"<g opacity='{(name is null ? "0.25" : "1")}'>{shape} fill='{colour}' stroke='#000' stroke-width='{Number(unit * 0.12)}'><title>{tip}</title></{Tag(pin.Kind)}>";
        if (name is not null)
        {
            html += $"<text x='{Number(name.X)}' y='{Number(name.Y)}' text-anchor='{name.Anchor}'"
                + $" font-size='{Number(unit * (pin.Kind == "objective" ? 0.9 : 1.25))}' stroke-width='{Number(unit * 0.3)}'>{Encode(name.Text)}</text>";
        }

        return html + "</g>";
    }

    private static string Tag(string kind) => kind switch { "extract" => "rect", "transit" => "path", _ => "circle" };
}
