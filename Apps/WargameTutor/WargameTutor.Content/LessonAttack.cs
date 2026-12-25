using System.Collections.Immutable;
using System.Globalization;
using WargameTutor.Rules;

namespace WargameTutor.Content;

/// <summary>A resolved attack within a lesson, and the values its wording can refer to.</summary>
public sealed class LessonAttack
{
    private readonly Placement _shooter;
    private readonly Placement _target;
    private readonly WeaponDefinition _weapon;
    private readonly ImmutableArray<AttackStep> _steps;

    private LessonAttack(
        Placement shooter,
        Placement target,
        WeaponDefinition weapon,
        ActionResult.Resolved result
    )
    {
        _shooter = shooter;
        _target = target;
        _weapon = weapon;
        _steps = result.Steps;
        After = result.State;
    }

    /// <summary>The battlefield once damage has been inflicted.</summary>
    public GameState After { get; }

    /// <exception cref="InvalidOperationException">The target is not legal, or the dice ran out.</exception>
    public static LessonAttack Resolve(
        LessonScene scene,
        LessonStep.ChooseTarget choice,
        string targetId,
        GameState state,
        IDice dice
    )
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(choice);

        var action = new ShootAction(choice.ShooterId, choice.WeaponId, targetId);
        if (ShootingRules.Resolve(state, action, dice) is not ActionResult.Resolved resolved)
            throw new InvalidOperationException($"'{targetId}' is not a legal target.");

        var shooter = scene.GetPlacement(choice.ShooterId);
        return new LessonAttack(
            shooter,
            scene.GetPlacement(targetId),
            GetWeapon(shooter, choice.WeaponId),
            resolved
        );
    }

    /// <summary>Values for the wording of the target choice, before a target is known.</summary>
    public static Dictionary<string, string> ChoiceValues(
        LessonScene scene,
        LessonStep.ChooseTarget choice
    )
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(choice);

        var shooter = scene.GetPlacement(choice.ShooterId);
        var weapon = GetWeapon(shooter, choice.WeaponId);
        return new Dictionary<string, string>
        {
            ["shooter"] = shooter.Unit.Name,
            ["weapon"] = weapon.Name,
            ["range"] = Number(weapon.Profile.RangeInches),
        };
    }

    public static Dictionary<string, string> OutOfRangeValues(
        LessonScene scene,
        LessonStep.ChooseTarget choice,
        string targetId,
        float distanceInches
    )
    {
        var values = ChoiceValues(scene, choice);
        values["target"] = scene.GetPlacement(targetId).Unit.Name;
        values["distance"] = distanceInches.ToString("0.#", CultureInfo.InvariantCulture);
        return values;
    }

    /// <summary>The rules step for a stage, or null if the attack ended before it.</summary>
    public AttackStep? GetStep(AttackStage stage) =>
        stage switch
        {
            AttackStage.Hit => Find<AttackStep.HitRoll>(),
            AttackStage.Wound => Find<AttackStep.WoundRoll>(),
            AttackStage.Save => Find<AttackStep.SaveRoll>(),
            AttackStage.Damage => Find<AttackStep.InflictDamage>(),
            _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, null),
        };

    /// <summary>The lowest roll that succeeds, or null if none can.</summary>
    public int? GetNeeded(AttackStage stage) =>
        stage switch
        {
            AttackStage.Hit => _weapon.Profile.Skill,
            AttackStage.Wound => NeededToWound,
            AttackStage.Save => NeededToSave,
            _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, null),
        };

    /// <summary>Whether <paramref name="stage"/> left nothing to resolve, ending the attack early.</summary>
    public bool EndsAt(AttackStage stage) =>
        stage switch
        {
            AttackStage.Hit => Hits == 0,
            AttackStage.Wound => Wounds == 0,
            AttackStage.Save => Unsaved == 0,
            _ => false,
        };

    /// <summary>
    /// Values available once <paramref name="revealed"/> has been shown, or before any dice if null. Later
    /// results are left out so that wording cannot spoil them.
    /// </summary>
    public Dictionary<string, string> GetValues(AttackStage? revealed)
    {
        var gather = Find<AttackStep.GatherDice>()!;
        var weapon = _weapon.Profile;
        var target = _target.Unit.Profile;
        var values = new Dictionary<string, string>
        {
            ["shooter"] = _shooter.Unit.Name,
            ["target"] = _target.Unit.Name,
            ["weapon"] = _weapon.Name,
            ["range"] = Number(weapon.RangeInches),
            ["models"] = Number(gather.FiringModelIds.Length),
            ["attacksPerModel"] = Number(gather.AttacksPerModel),
            ["attacks"] = Number(gather.TotalAttacks),
            ["skill"] = Needed(weapon.Skill),
            ["strength"] = Number(weapon.Strength),
            ["toughness"] = Number(target.Toughness),
            ["save"] = Needed(target.Save),
            ["ap"] = Number(weapon.ArmourPenetration),
            ["damage"] = Number(weapon.Damage),
            ["woundsEach"] = Number(target.Wounds),
            ["neededToWound"] = Needed(NeededToWound),
            ["neededToSave"] = Needed(NeededToSave),
        };

        if (revealed >= AttackStage.Hit)
        {
            values["hits"] = Number(Hits);
            values["misses"] = Number(gather.TotalAttacks - Hits);
        }

        if (revealed >= AttackStage.Wound)
            values["wounds"] = Number(Wounds);

        if (revealed >= AttackStage.Save)
        {
            values["saved"] = Number(Wounds - Unsaved);
            values["unsaved"] = Number(Unsaved);
        }

        if (revealed >= AttackStage.Damage)
        {
            var allocated = Find<AttackStep.InflictDamage>()?.Attacks ?? [];
            values["woundsLost"] = Number(allocated.Sum(attack => attack.WoundsLost));
            values["destroyed"] = Number(allocated.Count(attack => attack.Destroyed));
            values["remaining"] = Number(After.GetUnit(_target.Id).Models.Length);
        }

        return values;
    }

    private int Hits => Find<AttackStep.HitRoll>()?.Dice.Count(die => die.Succeeded) ?? 0;

    private int Wounds => Find<AttackStep.WoundRoll>()?.Dice.Count(die => die.Succeeded) ?? 0;

    private int Unsaved =>
        Find<AttackStep.SaveRoll>()?.Dice.Count(die => die.Outcome == SaveOutcome.Failed) ?? 0;

    private int NeededToWound =>
        ShootingRules.NeededToWound(_weapon.Profile.Strength, _target.Unit.Profile.Toughness);

    private int? NeededToSave =>
        ShootingRules.NeededToSave(_target.Unit.Profile, _weapon.Profile.ArmourPenetration);

    private T? Find<T>()
        where T : AttackStep => _steps.OfType<T>().FirstOrDefault();

    private static WeaponDefinition GetWeapon(Placement shooter, string weaponId) =>
        shooter.Unit.Weapons.First(weapon => weapon.Profile.Id == weaponId);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Needed(int? value) =>
        value is { } number ? $"{Number(number)}+" : "impossible";
}
