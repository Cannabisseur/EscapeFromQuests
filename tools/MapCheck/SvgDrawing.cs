using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace MapCheck;

/// <summary>
/// A downloaded map SVG and filtered copies of it, one per floor view. The copies are only ever shown
/// through an image element, and anything that could run is removed from them anyway.
/// </summary>
internal sealed class SvgDrawing
{
    private readonly XDocument _document;

    private SvgDrawing(XDocument document, double[] viewBox)
    {
        _document = document;
        MinX = viewBox[0];
        MinY = viewBox[1];
        Width = viewBox[2];
        Height = viewBox[3];
    }

    public double MinX { get; }
    public double MinY { get; }
    public double Width { get; }
    public double Height { get; }

    public static SvgDrawing Load(string path)
    {
        using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        var document = XDocument.Load(reader);
        var viewBox = document.Root?.Attribute("viewBox")?.Value.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(part => double.Parse(part, CultureInfo.InvariantCulture))
            .ToArray();
        if (viewBox is not [_, _, > 0, > 0])
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} has no viewBox.");
        }

        document.Descendants().Where(e => e.Name.LocalName is "script" or "foreignObject").Remove();
        document.Descendants().Attributes()
            .Where(a => a.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase)
                || (a.Name.LocalName == "href" && !a.Value.StartsWith('#')))
            .Remove();
        return new SvgDrawing(document, viewBox);
    }

    /// <summary>
    /// Writes a copy with the ground group and, over it, one floor's group. As tarkov-dev does it, groups
    /// marked data-keep-with-group belong to the group they name, and the ground is faded under a floor.
    /// </summary>
    public void Save(string path, string? ground, string? floor, bool fadeGround)
    {
        var copy = new XDocument(_document);
        var groups = copy.Root!.Elements().Where(e => e.Name.LocalName == "g" && e.Attribute("id") is not null).ToList();
        foreach (var group in groups)
        {
            var id = group.Attribute("id")!.Value;
            var keptWith = group.Attribute("data-keep-with-group")?.Value;
            if (floor is not null && (id == floor || keptWith == floor))
            {
                // On top of the ground, also where the file has it underneath (basements).
                group.Remove();
                copy.Root.Add(group);
            }
            else if (ground is not null && id != ground && keptWith != ground)
            {
                group.Remove();
            }
            else if (fadeGround)
            {
                group.SetAttributeValue("opacity", "0.3");
            }
        }

        copy.Save(path);
    }
}
