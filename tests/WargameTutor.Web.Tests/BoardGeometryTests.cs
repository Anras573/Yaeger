using System.Collections.Immutable;
using System.Numerics;
using WargameTutor.Rules;
using WargameTutor.Web.Board;

namespace WargameTutor.Web.Tests;

public class BoardGeometryTests
{
    private static readonly Vector2 Board = new(44f, 30f);

    [Theory]
    [InlineData(880f, 600f)]
    [InlineData(300f, 600f)]
    [InlineData(1600f, 400f)]
    public void ToBoard_ShouldReverseTheCamera(float width, float height)
    {
        var canvas = new Vector2(width, height);
        var point = new Vector2(4f, 11f);
        var clip = Vector4.Transform(
            new Vector4(point, 0f, 1f),
            BoardGeometry.ViewProjection(Board, canvas)
        );

        var actual = BoardGeometry.ToBoard(new Vector2(clip.X, clip.Y), Board, canvas);

        Assert.Equal(0f, Vector2.Distance(point, actual), 3);
    }

    [Theory]
    [InlineData(300f, 600f)]
    [InlineData(1600f, 400f)]
    public void ViewProjection_ShouldKeepTheWholeBoardVisible(float width, float height)
    {
        var clip = Vector4.Transform(
            new Vector4(Board, 0f, 1f),
            BoardGeometry.ViewProjection(Board, new Vector2(width, height))
        );

        Assert.InRange(clip.X, 0f, 1.0001f);
        Assert.InRange(clip.Y, 0f, 1.0001f);
    }

    [Theory]
    [InlineData(10f, "near")]
    [InlineData(10.9f, "near")]
    [InlineData(11.6f, "far")]
    [InlineData(20f, null)]
    public void FindUnit_ShouldReturnTheClosestUnitUnderThePoint(float x, string? expected)
    {
        var state = new GameState([UnitAt("near", 10f), UnitAt("far", 12f)]);

        Assert.Equal(expected, BoardGeometry.FindUnit(state, new Vector2(x, 0f)));
    }

    [Fact]
    public void Outline_ShouldLeaveOutPartsInsideAnotherCircle()
    {
        Vector2[] centres = [Vector2.Zero, new(2f, 0f)];

        var segments = BoardGeometry.Outline(centres, 5f, 90).ToList();

        Assert.InRange(segments.Count, 91, 179);
        Assert.All(
            segments,
            segment =>
                Assert.All(
                    centres,
                    centre => Assert.True(Vector2.Distance(centre, segment.From) > 4.9f)
                )
        );
    }

    [Fact]
    public void Outline_ShouldHaveNoGaps()
    {
        var centres = Enumerable.Range(0, 5).Select(i => new Vector2(0f, i * 2f)).ToList();

        var ends = BoardGeometry
            .Outline(centres, 24.6f, 720)
            .SelectMany(segment => new[] { segment.From, segment.To })
            .Where(point => point.X > 0f)
            .Select(point => point.Y)
            .Order()
            .ToList();
        var segments = BoardGeometry
            .Outline(centres, 24.6f, 720)
            .Where(segment => segment.From.X > 0f && segment.To.X > 0f)
            .ToList();

        // Every height between two ends is covered by some segment.
        Assert.All(
            ends.Zip(ends.Skip(1)).Where(pair => pair.Second - pair.First > 0.01f),
            pair =>
            {
                var height = (pair.First + pair.Second) / 2f;
                Assert.Contains(segments, s => s.From.Y <= height && s.To.Y >= height);
            }
        );
    }

    private static Unit UnitAt(string id, float x) =>
        new(
            id,
            Side.Opponent,
            new ModelProfile(3, 5, null, 1, 25.4f),
            [],
            ImmutableArray.Create(new Model(1, new Vector2(x, 0f), 1))
        );
}
