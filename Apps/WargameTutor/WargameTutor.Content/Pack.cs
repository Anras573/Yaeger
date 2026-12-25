using System.Collections.Immutable;
using System.Numerics;
using WargameTutor.Rules;

namespace WargameTutor.Content;

/// <summary>A validated set of units, and the lessons that use them.</summary>
public sealed record Pack(
    string Id,
    string Name,
    ImmutableArray<UnitDefinition> Units,
    ImmutableArray<Lesson> Lessons
);

public sealed record WeaponDefinition(string Name, WeaponProfile Profile);

/// <summary>A unit as described by a pack, before it is placed on a battlefield.</summary>
public sealed record UnitDefinition(
    string Id,
    string Name,
    ImmutableArray<string> Keywords,
    ModelProfile Profile,
    int ModelCount,
    ImmutableArray<WeaponDefinition> Weapons
)
{
    /// <summary>
    /// Creates a full-strength unit with one model at each position, in inches. Model ids are numbered
    /// from 1 and are unique only within the unit.
    /// </summary>
    /// <param name="unitId">Identifies this unit in the battle, so one definition can be used twice.</param>
    public Unit Deploy(string unitId, Side side, ImmutableArray<Vector2> positions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);
        if (positions.IsDefault || positions.Length != ModelCount)
            throw new ArgumentException(
                $"Unit '{Id}' needs exactly {ModelCount} positions.",
                nameof(positions)
            );

        return new Unit(
            unitId,
            side,
            Profile,
            [.. Weapons.Select(weapon => weapon.Profile)],
            [
                .. positions.Select(
                    (position, index) => new Model(index + 1, position, Profile.Wounds)
                ),
            ]
        );
    }
}
