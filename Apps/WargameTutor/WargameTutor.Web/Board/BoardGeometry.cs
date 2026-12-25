using System.Numerics;
using WargameTutor.Rules;
using Yaeger.Graphics;

namespace WargameTutor.Web.Board;

/// <summary>Maps between the screen and the battlefield, whose origin is its bottom-left corner.</summary>
public static class BoardGeometry
{
    // Bases are small on a phone, so a near miss still counts.
    private const float PickToleranceInches = 0.5f;

    // Segments that reach slightly into the next circle are kept, so the outline has no gaps.
    private const float OutlineOverlapInches = 0.01f;

    public static Matrix4x4 ViewProjection(Vector2 board, Vector2 canvasSize)
    {
        var aspect = Aspect(canvasSize);
        return new Camera2D(board / 2f, Zoom(board, aspect)).ViewProjection(aspect);
    }

    /// <summary>Converts normalised device coordinates to inches on the battlefield.</summary>
    public static Vector2 ToBoard(Vector2 ndc, Vector2 board, Vector2 canvasSize)
    {
        var aspect = Aspect(canvasSize);
        return board / 2f + ndc * new Vector2(aspect, 1f) / Zoom(board, aspect);
    }

    /// <summary>The unit with a model at <paramref name="point"/>, or null.</summary>
    public static string? FindUnit(GameState state, Vector2 point) =>
        state
            .Units.SelectMany(unit =>
                unit.Models.Select(model =>
                    (
                        unit.Id,
                        Distance: Vector2.Distance(model.Position, point)
                            - unit.Profile.BaseRadiusInches
                    )
                )
            )
            .Where(candidate => candidate.Distance <= PickToleranceInches)
            .OrderBy(candidate => candidate.Distance)
            .Select(candidate => candidate.Id)
            .FirstOrDefault();

    /// <summary>
    /// The outer edge of the area within <paramref name="radius"/> of any centre, as line segments. Parts
    /// of a circle that lie inside another are left out.
    /// </summary>
    public static IEnumerable<(Vector2 From, Vector2 To)> Outline(
        IReadOnlyCollection<Vector2> centres,
        float radius,
        int segmentsPerCircle
    )
    {
        foreach (var centre in centres)
        {
            for (var i = 0; i < segmentsPerCircle; i++)
            {
                var from = PointAt(centre, radius, i, segmentsPerCircle);
                var to = PointAt(centre, radius, i + 1, segmentsPerCircle);
                var middle = PointAt(centre, radius, i + 0.5f, segmentsPerCircle);
                if (
                    centres.All(other =>
                        other == centre
                        || Vector2.Distance(other, middle) >= radius - OutlineOverlapInches
                    )
                )
                    yield return (from, to);
            }
        }
    }

    private static Vector2 PointAt(Vector2 centre, float radius, float step, int steps)
    {
        var (sin, cos) = MathF.SinCos(step / steps * MathF.Tau);
        return centre + new Vector2(cos, sin) * radius;
    }

    private static float Aspect(Vector2 canvasSize) =>
        MathF.Max(canvasSize.X, 1f) / MathF.Max(canvasSize.Y, 1f);

    // At zoom 1 the camera shows 2 units vertically and 2 * aspect horizontally. Fit the whole board.
    private static float Zoom(Vector2 board, float aspect) =>
        MathF.Min(2f / board.Y, 2f * aspect / board.X);
}
