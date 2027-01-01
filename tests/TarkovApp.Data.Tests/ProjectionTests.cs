namespace TarkovApp.Data.Tests;

public sealed class ProjectionTests
{
    // Values from tarkov-dev's src/data/maps.json and positions checked by eye.
    private static readonly MapProjectionInfo Customs = new()
    {
        Kind = "svg",
        Rotation = 180,
        Transform = [0.23896557775529176, 168.6241482183996, 0.23896557775529176, 136.3617596092633],
        Bounds = [[705.64, -305.53], [-365.64, 235.54]],
        SvgBounds = [[698, -307], [-372, 237]],
    };

    private static readonly MapProjectionInfo Factory = new()
    {
        Kind = "svg",
        Rotation = 90,
        Bounds = [[85.54, -83.54], [-71.54, 73.54]],
        SvgBounds = [[77, -64.5], [-65.5, 67.4]],
    };

    private static readonly MapProjectionInfo Lab = new()
    {
        Kind = "tiles",
        Rotation = 270,
        Transform = [0.575, 281.2, 0.575, 193.7],
        Bounds = [[-80, -477], [-287, -193]],
        TileSize = 175,
    };

    [Fact]
    public void Customs_dorms_exit_lands_where_the_research_found_it()
    {
        var (x, y) = MapProjection.ToSvg(Customs, 1062.4827, 535.17401, 181.08, 213.25);

        Assert.Equal(513.3, x, 0.5);
        Assert.Equal(514.1, y, 0.5);
    }

    [Fact]
    public void Factory_gate_0_lands_where_the_research_found_it()
    {
        var (x, y) = MapProjection.ToSvg(Factory, 130.81831, 141.23242, -63.67, 55.88);

        Assert.Equal(11.4, x, 0.2);
        Assert.Equal(139.5, y, 0.2);
    }

    [Fact]
    public void Lab_parking_gate_lands_where_the_research_found_it()
    {
        var (x, y) = MapProjection.ToTilePixel(Lab, -231.46, -457.77, 1);

        Assert.Equal(36, x, 1.0);
        Assert.Equal(121, y, 1.0);
    }

    [Theory]
    [InlineData(1, 0, 0, 1, 0)]
    [InlineData(1, 0, 90, 0, 1)]
    [InlineData(1, 0, 180, -1, 0)]
    [InlineData(0, 1, 270, 1, 0)]
    public void Rotation_turns_the_ground_plane(double x, double z, double degrees, double rotatedX, double rotatedY)
    {
        var (rx, ry) = MapProjection.Rotate(x, z, degrees);

        Assert.Equal(rotatedX, rx, 1e-9);
        Assert.Equal(rotatedY, ry, 1e-9);
    }

    [Fact]
    public void The_bounds_corners_span_the_tile_at_zoom_0()
    {
        var (leftX, _) = MapProjection.ToTilePixel(Customs, 705.64, -305.53, 0);
        var (rightX, _) = MapProjection.ToTilePixel(Customs, -365.64, 235.54, 0);

        Assert.Equal(0, leftX, 0.001);
        Assert.Equal(256, rightX, 0.001);
    }

    [Fact]
    public void Distance_outside_the_bounds_is_zero_inside()
    {
        Assert.Equal(0, MapProjection.OutsideBounds(Customs, 0, 0));
        Assert.Equal(0, MapProjection.OutsideBounds(Customs, 705.64, 235.54));
        Assert.Equal(10, MapProjection.OutsideBounds(Customs, 715.64, 0), 1e-9);
        Assert.Equal(5, MapProjection.OutsideBounds(Customs, 708.64, -309.53), 1e-9);
    }
}
