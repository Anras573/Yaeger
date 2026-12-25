using System.Collections.Immutable;
using System.Numerics;

namespace WargameTutor.Rules;

public enum Side
{
    Player,
    Opponent,
}

/// <summary>A model on the battlefield. <paramref name="Position"/> is its base centre, in inches.</summary>
public sealed record Model(int Id, Vector2 Position, int WoundsRemaining);

/// <summary>A unit whose models all share one profile and carry the same weapons.</summary>
/// <param name="Models">Surviving models only; destroyed models are removed.</param>
public sealed record Unit(
    string Id,
    Side Side,
    ModelProfile Profile,
    ImmutableArray<WeaponProfile> Weapons,
    ImmutableArray<Model> Models
)
{
    public bool IsDestroyed => Models.IsEmpty;
}

/// <summary>An immutable snapshot of the battle.</summary>
public sealed record GameState(ImmutableArray<Unit> Units)
{
    public Unit GetUnit(string id) =>
        Units.FirstOrDefault(unit => unit.Id == id)
        ?? throw new ArgumentException($"There is no unit '{id}'.", nameof(id));

    internal GameState WithUnit(Unit updated) =>
        new(Units.Select(unit => unit.Id == updated.Id ? updated : unit).ToImmutableArray());
}
