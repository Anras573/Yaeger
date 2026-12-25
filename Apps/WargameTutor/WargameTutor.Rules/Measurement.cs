using System.Numerics;

namespace WargameTutor.Rules;

/// <summary>Distances on the battlefield, in inches, between the closest edges of round bases.</summary>
public static class Measurement
{
    private const float MmPerInch = 25.4f;

    // Absorbs float rounding, so a model placed exactly at maximum range counts as in range.
    private const float Tolerance = 0.001f;

    public static float Between(
        Vector2 positionA,
        ModelProfile profileA,
        Vector2 positionB,
        ModelProfile profileB
    )
    {
        var radii = (profileA.BaseMm + profileB.BaseMm) / 2f / MmPerInch;
        return MathF.Max(0f, Vector2.Distance(positionA, positionB) - radii);
    }

    internal static bool IsWithin(float distance, int range) => distance <= range + Tolerance;

    internal static float ToClosest(Model model, Unit unit, Unit target) =>
        target.Models.Min(other =>
            Between(model.Position, unit.Profile, other.Position, target.Profile)
        );
}
