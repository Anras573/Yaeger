using System.Collections.Immutable;

namespace WargameTutor.Rules;

/// <summary>Validates and resolves shooting. Dice are resolved in batches, one stage at a time.</summary>
public static class ShootingRules
{
    /// <summary>Returns why <paramref name="action"/> is illegal, or null if it is allowed.</summary>
    /// <exception cref="ArgumentException">The action names a unit or weapon that does not exist.</exception>
    public static IllegalAction? Validate(GameState state, ShootAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);

        var shooter = state.GetUnit(action.ShooterId);
        var target = state.GetUnit(action.TargetId);
        var weapon = GetWeapon(shooter, action.WeaponId);

        if (shooter.IsDestroyed)
            return new IllegalAction.ShooterDestroyed();
        if (shooter.Side == target.Side)
            return new IllegalAction.TargetIsFriendly();
        if (target.IsDestroyed)
            return new IllegalAction.TargetDestroyed();

        var closest = shooter.Models.Min(model => Measurement.ToClosest(model, shooter, target));
        return Measurement.IsWithin(closest, weapon.RangeInches)
            ? null
            : new IllegalAction.OutOfRange(closest, weapon.RangeInches);
    }

    /// <summary>Resolves <paramref name="action"/>, leaving <paramref name="state"/> untouched.</summary>
    /// <exception cref="ArgumentException">The action names a unit or weapon that does not exist.</exception>
    public static ActionResult Resolve(GameState state, ShootAction action, IDice dice)
    {
        ArgumentNullException.ThrowIfNull(dice);

        if (Validate(state, action) is { } reason)
            return new ActionResult.Rejected(reason);

        var shooter = state.GetUnit(action.ShooterId);
        var target = state.GetUnit(action.TargetId);
        var weapon = GetWeapon(shooter, action.WeaponId);
        var steps = ImmutableArray.CreateBuilder<AttackStep>();

        var gather = GatherDice(shooter, target, weapon);
        steps.Add(gather);

        var hits = Roll(gather.TotalAttacks, weapon.Skill, dice);
        steps.Add(new AttackStep.HitRoll(weapon.Skill, hits));
        var hitCount = hits.Count(die => die.Succeeded);
        if (hitCount == 0)
            return new ActionResult.Resolved(state, steps.ToImmutable());

        var toughness = target.Profile.Toughness;
        var neededToWound = NeededToWound(weapon.Strength, toughness);
        var wounds = Roll(hitCount, neededToWound, dice);
        steps.Add(new AttackStep.WoundRoll(neededToWound, weapon.Strength, toughness, wounds));
        var woundCount = wounds.Count(die => die.Succeeded);
        if (woundCount == 0)
            return new ActionResult.Resolved(state, steps.ToImmutable());

        var saves = RollSaves(woundCount, target.Profile, weapon.ArmourPenetration, dice);
        steps.Add(
            new AttackStep.SaveRoll(
                NeededToSave(target.Profile, weapon.ArmourPenetration),
                target.Profile.Save,
                weapon.ArmourPenetration,
                target.Profile.Invulnerable,
                saves
            )
        );

        var (damaged, damage) = InflictDamage(target, saves, weapon.Damage);
        steps.Add(damage);
        return new ActionResult.Resolved(state.WithUnit(damaged), steps.ToImmutable());
    }

    /// <summary>The lowest roll that wounds.</summary>
    public static int NeededToWound(int strength, int toughness)
    {
        if (strength >= toughness * 2)
            return 2;
        if (strength > toughness)
            return 3;
        if (strength == toughness)
            return 4;
        return strength * 2 <= toughness ? 6 : 5;
    }

    /// <summary>The lowest roll that saves, or null if no roll can.</summary>
    public static int? NeededToSave(ModelProfile profile, int armourPenetration)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var armour = profile.Save - armourPenetration;
        var needed = Math.Min(armour, profile.Invulnerable ?? armour);
        return needed <= 6 ? needed : null;
    }

    private static WeaponProfile GetWeapon(Unit unit, string weaponId) =>
        unit.Weapons.FirstOrDefault(weapon => weapon.Id == weaponId)
        ?? throw new ArgumentException(
            $"Unit '{unit.Id}' has no weapon '{weaponId}'.",
            nameof(weaponId)
        );

    private static AttackStep.GatherDice GatherDice(Unit shooter, Unit target, WeaponProfile weapon)
    {
        // Range is checked per model, so part of a unit can fire while the rest cannot.
        var inRange = shooter.Models.ToLookup(
            model =>
                Measurement.IsWithin(
                    Measurement.ToClosest(model, shooter, target),
                    weapon.RangeInches
                ),
            model => model.Id
        );
        return new AttackStep.GatherDice([.. inRange[true]], [.. inRange[false]], weapon.Attacks);
    }

    private static ImmutableArray<DieResult> Roll(int count, int needed, IDice dice)
    {
        var results = ImmutableArray.CreateBuilder<DieResult>(count);
        for (var i = 0; i < count; i++)
        {
            var value = dice.RollD6();
            results.Add(new DieResult(value, value >= needed));
        }

        return results.MoveToImmutable();
    }

    private static ImmutableArray<SaveResult> RollSaves(
        int count,
        ModelProfile profile,
        int armourPenetration,
        IDice dice
    )
    {
        var results = ImmutableArray.CreateBuilder<SaveResult>(count);
        for (var i = 0; i < count; i++)
        {
            var value = dice.RollD6();
            var modified = value + armourPenetration;
            results.Add(new SaveResult(value, modified, GetOutcome(value, modified, profile)));
        }

        return results.MoveToImmutable();
    }

    private static SaveOutcome GetOutcome(int value, int modified, ModelProfile profile)
    {
        // The invulnerable save is checked first and ignores armour penetration.
        if (value >= profile.Invulnerable)
            return SaveOutcome.SavedByInvulnerable;
        return modified >= profile.Save ? SaveOutcome.SavedByArmour : SaveOutcome.Failed;
    }

    private static (Unit Target, AttackStep.InflictDamage Step) InflictDamage(
        Unit target,
        ImmutableArray<SaveResult> saves,
        int damage
    )
    {
        var models = target.Models;
        var attacks = ImmutableArray.CreateBuilder<AllocatedAttack>();

        foreach (var save in saves.OrderBy(save => save.Value))
        {
            if (models.IsEmpty)
                break;

            var model = SelectModel(models, target.Profile);
            if (save.Outcome != SaveOutcome.Failed)
            {
                attacks.Add(new AllocatedAttack(save, model.Id, 0, false));
                continue;
            }

            var lost = Math.Min(damage, model.WoundsRemaining);
            var remaining = model.WoundsRemaining - lost;
            models =
                remaining == 0
                    ? models.Remove(model)
                    : models.Replace(model, model with { WoundsRemaining = remaining });
            attacks.Add(new AllocatedAttack(save, model.Id, lost, remaining == 0));
        }

        var step = new AttackStep.InflictDamage(
            damage,
            attacks.ToImmutable(),
            saves.Length - attacks.Count
        );
        return (target with { Models = models }, step);
    }

    // A wounded model must be chosen if there is one. Otherwise the defender may pick any model; taking
    // them in list order keeps results repeatable until a lesson needs that choice.
    private static Model SelectModel(ImmutableArray<Model> models, ModelProfile profile) =>
        models.FirstOrDefault(model => model.WoundsRemaining < profile.Wounds) ?? models[0];
}
