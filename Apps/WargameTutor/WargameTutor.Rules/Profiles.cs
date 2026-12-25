namespace WargameTutor.Rules;

/// <summary>The characteristics shared by every model in a unit.</summary>
public sealed record ModelProfile
{
    public ModelProfile(int toughness, int save, int? invulnerable, int wounds, float baseMm)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(toughness, 1);
        Guard.Target(save, nameof(save));
        if (invulnerable is { } value)
            Guard.Target(value, nameof(invulnerable));
        ArgumentOutOfRangeException.ThrowIfLessThan(wounds, 1);
        if (!float.IsFinite(baseMm) || baseMm <= 0f)
            throw new ArgumentOutOfRangeException(nameof(baseMm), baseMm, "Must be positive.");

        Toughness = toughness;
        Save = save;
        Invulnerable = invulnerable;
        Wounds = wounds;
        BaseMm = baseMm;
    }

    public int Toughness { get; }

    public int Save { get; }

    public int? Invulnerable { get; }

    public int Wounds { get; }

    /// <summary>Diameter of the round base in millimetres.</summary>
    public float BaseMm { get; }

    public float BaseRadiusInches => BaseMm / 2f / 25.4f;
}

/// <summary>A ranged weapon.</summary>
public sealed record WeaponProfile
{
    public WeaponProfile(
        string id,
        int rangeInches,
        int attacks,
        int skill,
        int strength,
        int armourPenetration,
        int damage
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentOutOfRangeException.ThrowIfLessThan(rangeInches, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(attacks, 1);
        Guard.Target(skill, nameof(skill));
        ArgumentOutOfRangeException.ThrowIfLessThan(strength, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(armourPenetration, 0);
        ArgumentOutOfRangeException.ThrowIfLessThan(damage, 1);

        Id = id;
        RangeInches = rangeInches;
        Attacks = attacks;
        Skill = skill;
        Strength = strength;
        ArmourPenetration = armourPenetration;
        Damage = damage;
    }

    public string Id { get; }

    public int RangeInches { get; }

    /// <summary>Dice rolled by each model firing this weapon.</summary>
    public int Attacks { get; }

    public int Skill { get; }

    public int Strength { get; }

    /// <summary>Zero or negative; added to the save roll.</summary>
    public int ArmourPenetration { get; }

    public int Damage { get; }
}

internal static class Guard
{
    /// <summary>
    /// A "needs N+" value. Keeping these within 2-6 is what makes a natural 1 always fail and, for hit
    /// rolls, a natural 6 always succeed.
    /// </summary>
    public static void Target(int value, string name)
    {
        if (value is < 2 or > 6)
            throw new ArgumentOutOfRangeException(name, value, "Must be between 2 and 6.");
    }
}
