namespace TarkovApp.Data.Tests;

public sealed class FloorTests
{
    private static readonly MapFloor Base = new(MapFloors.BaseId, "Ground", "G", null, [new([-10, 3], null)]);

    private static readonly MapFloor Second = new("2nd", "2nd Floor", "S", null,
        [new([3, 6], [new FloorArea(20, 20, -20, -20, "dorms")])]);

    private static Pin At(double x, double y, double z, double? top = null, double? bottom = null) =>
        new() { Id = "p", Kind = "objective", Title = "t", X = x, Y = y, Z = z, Top = top, Bottom = bottom };

    [Theory]
    [InlineData(4, null, null, FloorMatch.Full)]
    [InlineData(3, null, null, FloorMatch.Full)] // the lower height belongs to the floor
    [InlineData(6, null, null, FloorMatch.None)] // the upper height does not
    [InlineData(2.9, null, null, FloorMatch.None)]
    [InlineData(2.9, 3.5, 2.5, FloorMatch.Partial)] // top and bottom win over y
    [InlineData(100, 5.0, 4.0, FloorMatch.Full)]
    public void A_floor_covers_a_height_range(double y, double? top, double? bottom, FloorMatch expected) =>
        Assert.Equal(expected, MapFloors.Match(Second, 0, y, 0, top, bottom));

    [Fact]
    public void Rectangles_limit_a_floor()
    {
        Assert.Equal(FloorMatch.Full, MapFloors.Match(Second, 20, 4, -20));
        Assert.Equal(FloorMatch.None, MapFloors.Match(Second, 21, 4, 0));
    }

    [Fact]
    public void A_pin_wholly_on_an_overlay_leaves_the_base_view()
    {
        MapFloor[] floors = [Base, Second];
        var upstairs = At(0, 4, 0);
        var outside = At(50, 1, 0);

        Assert.False(MapFloors.IsShownOn(floors, Base, upstairs));
        Assert.True(MapFloors.IsShownOn(floors, Second, upstairs));
        Assert.True(MapFloors.IsShownOn(floors, Base, outside));
        Assert.False(MapFloors.IsShownOn(floors, Second, outside));
    }
}
