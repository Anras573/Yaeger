using System.Collections.Immutable;

namespace WargameTutor.Rules;

/// <summary>
/// One explained stage of an attack. Steps carry data rather than sentences, so lesson wording can
/// change without touching the rules. Stages with no dice to roll are omitted.
/// </summary>
public abstract record AttackStep
{
    private AttackStep() { }

    public sealed record GatherDice(
        ImmutableArray<int> FiringModelIds,
        ImmutableArray<int> OutOfRangeModelIds,
        int AttacksPerModel
    ) : AttackStep
    {
        public int TotalAttacks => FiringModelIds.Length * AttacksPerModel;
    }

    public sealed record HitRoll(int Needed, ImmutableArray<DieResult> Dice) : AttackStep;

    public sealed record WoundRoll(
        int Needed,
        int Strength,
        int Toughness,
        ImmutableArray<DieResult> Dice
    ) : AttackStep;

    /// <summary>All saves, in the order rolled.</summary>
    /// <param name="Needed">The lowest roll that saves, or null if no roll can.</param>
    public sealed record SaveRoll(
        int? Needed,
        int Save,
        int ArmourPenetration,
        int? Invulnerable,
        ImmutableArray<SaveResult> Dice
    ) : AttackStep;

    /// <summary>Saves applied from lowest to highest.</summary>
    /// <param name="ExcessAttacks">Attacks lost because the whole unit was already destroyed.</param>
    public sealed record InflictDamage(
        int DamagePerAttack,
        ImmutableArray<AllocatedAttack> Attacks,
        int ExcessAttacks
    ) : AttackStep;
}

public readonly record struct DieResult(int Value, bool Succeeded);

public enum SaveOutcome
{
    Failed,
    SavedByArmour,
    SavedByInvulnerable,
}

/// <param name="Modified">The roll after armour penetration, as compared with the armour save.</param>
public readonly record struct SaveResult(int Value, int Modified, SaveOutcome Outcome);

/// <param name="WoundsLost">Wounds actually removed; damage beyond the model's last wound is wasted.</param>
public readonly record struct AllocatedAttack(
    SaveResult Save,
    int ModelId,
    int WoundsLost,
    bool Destroyed
);
