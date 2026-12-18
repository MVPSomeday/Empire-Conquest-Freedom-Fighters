using Hexfront.Core;
using Xunit;

namespace Hexfront.Core.Tests;

public class HexTests
{
    [Fact]
    public void Distance_between_neighbors_is_one()
    {
        var origin = new HexCoord(3, -2);
        foreach (var n in origin.Neighbors())
            Assert.Equal(1, origin.DistanceTo(n));
    }

    [Fact]
    public void Distance_is_symmetric_and_correct_for_a_straight_line()
    {
        var a = new HexCoord(0, 0);
        var b = new HexCoord(4, 0);
        Assert.Equal(4, a.DistanceTo(b));
        Assert.Equal(4, b.DistanceTo(a));
    }

    [Fact]
    public void Range_has_the_expected_number_of_hexes()
    {
        // 1 + 3*r*(r+1)
        Assert.Equal(1, new HexCoord(0, 0).Range(0).Count());
        Assert.Equal(7, new HexCoord(0, 0).Range(1).Count());
        Assert.Equal(19, new HexCoord(5, -3).Range(2).Count());
        Assert.Equal(37, new HexCoord(0, 0).Range(3).Count());
    }

    [Fact]
    public void Offset_conversion_round_trips()
    {
        for (int row = -5; row < 12; row++)
        for (int col = -5; col < 12; col++)
        {
            var h = HexCoord.FromOffset(col, row);
            Assert.Equal((col, row), h.ToOffset());
        }
    }

    [Fact]
    public void World_conversion_round_trips_at_the_hex_center_and_near_it()
    {
        foreach (var h in new HexCoord(0, 0).Range(6))
        {
            var (x, z) = HexLayout.ToWorld(h);
            Assert.Equal(h, HexLayout.FromWorld(x, z));
            // A point a little way from the center still belongs to the same hex.
            Assert.Equal(h, HexLayout.FromWorld(x + 0.3, z - 0.2));
        }
    }

    [Fact]
    public void Neighbors_sit_one_hex_width_apart_in_world_space()
    {
        var (cx, cz) = HexLayout.ToWorld(new HexCoord(2, 2));
        foreach (var n in new HexCoord(2, 2).Neighbors())
        {
            var (nx, nz) = HexLayout.ToWorld(n);
            double dist = Math.Sqrt((nx - cx) * (nx - cx) + (nz - cz) * (nz - cz));
            Assert.Equal(Math.Sqrt(3.0), dist, 6);
        }
    }
}
