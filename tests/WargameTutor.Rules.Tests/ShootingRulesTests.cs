using System.Collections.Immutable;
using System.Numerics;

namespace WargameTutor.Rules.Tests;

public class ShootingRulesTests
{
    // 25.4 mm bases have a half-inch radius, so edge distance is centre distance minus one inch.
    private const float OneInchBase = 25.4f;

    private static readonly ShootAction Shoot = new("shooter", "rifle", "target");

    [Theory]
    [InlineData(8, 4, 2)]
    [InlineData(9, 4, 2)]
    [InlineData(7, 4, 3)]
    [InlineData(5, 4, 3)]
    [InlineData(4, 4, 4)]
    [InlineData(3, 4, 5)]
    [InlineData(4, 7, 5)]
    [InlineData(4, 8, 6)]
    [InlineData(2, 5, 6)]
    public void NeededToWound_ShouldFollowStrengthVersusToughness(
        int strength,
        int toughness,
        int expected
    )
    {
        Assert.Equal(expected, ShootingRules.NeededToWound(strength, toughness));
    }

    [Theory]
    [InlineData(3, null, 0, 3)]
    [InlineData(3, null, -1, 4)]
    [InlineData(5, null, -2, null)]
    [InlineData(5, 4, -2, 4)]
    [InlineData(3, 5, -1, 4)]
    public void NeededToSave_ShouldUseTheBetterSave(
        int save,
        int? invulnerable,
        int armourPenetration,
        int? expected
    )
    {
        var profile = Profile(save: save, invulnerable: invulnerable);

        Assert.Equal(expected, ShootingRules.NeededToSave(profile, armourPenetration));
    }

    [Fact]
    public void Resolve_ShouldCarryOnlySuccessesIntoTheNextStage()
    {
        var state = Battle(shooters: 2, targets: 3, weapon: Weapon(attacks: 2));

        // 4 attacks, 3 hits, 2 wounds, 1 failed save.
        var result = Resolve(state, 1, 4, 5, 6, 2, 4, 6, 6, 1);

        Assert.Equal(
            [4, 3, 2],
            [
                Step<AttackStep.HitRoll>(result).Dice.Length,
                Step<AttackStep.WoundRoll>(result).Dice.Length,
                Step<AttackStep.SaveRoll>(result).Dice.Length,
            ]
        );
        Assert.Equal(2, result.State.GetUnit("target").Models.Length);
    }

    [Fact]
    public void Resolve_ShouldStopAfterHitRoll_WhenEverythingMisses()
    {
        var result = Resolve(Battle(), 1);

        Assert.IsType<AttackStep.HitRoll>(result.Steps[^1]);
    }

    [Fact]
    public void Resolve_ShouldStopAfterWoundRoll_WhenNothingWounds()
    {
        var result = Resolve(Battle(), 6, 1);

        Assert.IsType<AttackStep.WoundRoll>(result.Steps[^1]);
    }

    [Fact]
    public void Resolve_ShouldFailHitOnOne_WhenSkillIsBest()
    {
        var result = Resolve(Battle(weapon: Weapon(skill: 2)), 1);

        Assert.False(Step<AttackStep.HitRoll>(result).Dice[0].Succeeded);
    }

    [Fact]
    public void Resolve_ShouldWoundOnSix_WhenTargetIsFarTougher()
    {
        var state = Battle(profile: Profile(toughness: 14), weapon: Weapon(strength: 1));

        var result = Resolve(state, 6, 6, 1);

        Assert.True(Step<AttackStep.WoundRoll>(result).Dice[0].Succeeded);
    }

    [Theory]
    [InlineData(3, null, 0, 3, SaveOutcome.SavedByArmour)]
    [InlineData(3, null, -1, 3, SaveOutcome.Failed)]
    [InlineData(3, 4, -3, 4, SaveOutcome.SavedByInvulnerable)]
    [InlineData(2, 5, 0, 4, SaveOutcome.SavedByArmour)]
    [InlineData(2, 2, 0, 1, SaveOutcome.Failed)]
    [InlineData(5, null, -2, 6, SaveOutcome.Failed)]
    public void Resolve_ShouldDecideSaveOutcome(
        int save,
        int? invulnerable,
        int armourPenetration,
        int roll,
        SaveOutcome expected
    )
    {
        var state = Battle(
            profile: Profile(save: save, invulnerable: invulnerable),
            weapon: Weapon(armourPenetration: armourPenetration)
        );

        var result = Resolve(state, 6, 6, roll);

        Assert.Equal(expected, Step<AttackStep.SaveRoll>(result).Dice[0].Outcome);
    }

    [Fact]
    public void Resolve_ShouldApplySavesFromLowestToHighest()
    {
        var state = Battle(shooters: 3, targets: 5);

        var result = Resolve(state, 6, 6, 6, 6, 6, 6, 5, 1, 3);

        Assert.Equal(
            [1, 3, 5],
            Step<AttackStep.InflictDamage>(result).Attacks.Select(attack => attack.Save.Value)
        );
    }

    [Fact]
    public void Resolve_ShouldDamageTheWoundedModelFirst()
    {
        var state = Battle(targets: 3, profile: Profile(wounds: 2));
        var target = state.GetUnit("target");
        var wounded = target.Models[1] with { WoundsRemaining = 1 };
        target = target with { Models = target.Models.SetItem(1, wounded) };

        var result = Resolve(new GameState([state.GetUnit("shooter"), target]), 6, 6, 1);

        Assert.Equal(
            wounded.Id,
            Assert.Single(Step<AttackStep.InflictDamage>(result).Attacks).ModelId
        );
    }

    [Fact]
    public void Resolve_ShouldNotCarryDamageToAnotherModel()
    {
        var state = Battle(targets: 2, profile: Profile(wounds: 2), weapon: Weapon(damage: 3));

        var result = Resolve(state, 6, 6, 1);

        var survivor = Assert.Single(result.State.GetUnit("target").Models);
        Assert.Equal(2, survivor.WoundsRemaining);
    }

    [Fact]
    public void Resolve_ShouldKeepModelWithRemainingWounds()
    {
        var result = Resolve(Battle(profile: Profile(wounds: 3)), 6, 6, 1);

        Assert.Equal(2, Assert.Single(result.State.GetUnit("target").Models).WoundsRemaining);
    }

    [Fact]
    public void Resolve_ShouldCountExcessAttacks_WhenUnitIsDestroyed()
    {
        var result = Resolve(Battle(shooters: 3), 6, 6, 6, 6, 6, 6, 1, 1, 1);

        Assert.Equal(2, Step<AttackStep.InflictDamage>(result).ExcessAttacks);
        Assert.True(result.State.GetUnit("target").IsDestroyed);
    }

    [Fact]
    public void Resolve_ShouldLeaveOriginalStateUntouched()
    {
        var state = Battle();

        Resolve(state, 6, 6, 1);

        Assert.Single(state.GetUnit("target").Models);
    }

    [Fact]
    public void Resolve_ShouldFireOnlyModelsInRange()
    {
        var state = Battle(shooters: 2, distance: 24f);
        var shooter = state.GetUnit("shooter");
        var moved = shooter.Models[1] with { Position = new Vector2(-1f, 0f) };
        shooter = shooter with { Models = shooter.Models.SetItem(1, moved) };

        var result = Resolve(new GameState([shooter, state.GetUnit("target")]), 1);

        var gather = Step<AttackStep.GatherDice>(result);
        Assert.Equal(shooter.Models[0].Id, Assert.Single(gather.FiringModelIds));
        Assert.Equal(moved.Id, Assert.Single(gather.OutOfRangeModelIds));
    }

    [Fact]
    public void Resolve_ShouldRejectWithoutRolling_WhenOutOfRange()
    {
        var dice = new ScriptedDice(6);

        var result = ShootingRules.Resolve(Battle(distance: 27f), Shoot, dice);

        var rejected = Assert.IsType<ActionResult.Rejected>(result);
        var reason = Assert.IsType<IllegalAction.OutOfRange>(rejected.Reason);
        Assert.Equal(27f, reason.DistanceInches, 3);
        Assert.Equal(24, reason.MaximumInches);
        Assert.Equal(1, dice.Remaining);
    }

    [Fact]
    public void Validate_ShouldAllowTargetExactlyAtMaximumRange()
    {
        Assert.Null(ShootingRules.Validate(Battle(distance: 24f), Shoot));
    }

    [Fact]
    public void Validate_ShouldRejectFriendlyTarget()
    {
        var action = Shoot with { TargetId = "shooter" };

        Assert.IsType<IllegalAction.TargetIsFriendly>(ShootingRules.Validate(Battle(), action));
    }

    [Fact]
    public void Validate_ShouldRejectDestroyedTarget()
    {
        Assert.IsType<IllegalAction.TargetDestroyed>(
            ShootingRules.Validate(Battle(targets: 0), Shoot)
        );
    }

    [Fact]
    public void Validate_ShouldRejectDestroyedShooter()
    {
        Assert.IsType<IllegalAction.ShooterDestroyed>(
            ShootingRules.Validate(Battle(shooters: 0), Shoot)
        );
    }

    [Fact]
    public void Validate_ShouldThrow_WhenUnitDoesNotExist()
    {
        Assert.Throws<ArgumentException>(() =>
            ShootingRules.Validate(Battle(), Shoot with { TargetId = "nobody" })
        );
    }

    [Fact]
    public void Validate_ShouldThrow_WhenWeaponDoesNotExist()
    {
        Assert.Throws<ArgumentException>(() =>
            ShootingRules.Validate(Battle(), Shoot with { WeaponId = "spoon" })
        );
    }

    private static ActionResult.Resolved Resolve(GameState state, params int[] rolls)
    {
        var dice = new ScriptedDice(rolls);
        var result = Assert.IsType<ActionResult.Resolved>(
            ShootingRules.Resolve(state, Shoot, dice)
        );
        Assert.Equal(0, dice.Remaining);
        return result;
    }

    private static TStep Step<TStep>(ActionResult.Resolved result)
        where TStep : AttackStep => Assert.Single(result.Steps.OfType<TStep>());

    private static ModelProfile Profile(
        int toughness = 4,
        int save = 6,
        int? invulnerable = null,
        int wounds = 1
    ) => new(toughness, save, invulnerable, wounds, OneInchBase);

    private static WeaponProfile Weapon(
        int attacks = 1,
        int skill = 4,
        int strength = 4,
        int armourPenetration = 0,
        int damage = 1
    ) => new("rifle", 24, attacks, skill, strength, armourPenetration, damage);

    /// <summary>Two stacked units, <paramref name="distance"/> inches apart from edge to edge.</summary>
    private static GameState Battle(
        int shooters = 1,
        int targets = 1,
        float distance = 12f,
        ModelProfile? profile = null,
        WeaponProfile? weapon = null
    )
    {
        var targetProfile = profile ?? Profile();
        return new GameState([
            new Unit(
                "shooter",
                Side.Player,
                Profile(),
                [weapon ?? Weapon()],
                Models(1, shooters, Vector2.Zero, 1)
            ),
            new Unit(
                "target",
                Side.Opponent,
                targetProfile,
                [],
                Models(101, targets, new Vector2(distance + 1f, 0f), targetProfile.Wounds)
            ),
        ]);
    }

    private static ImmutableArray<Model> Models(
        int firstId,
        int count,
        Vector2 position,
        int wounds
    ) => [.. Enumerable.Range(firstId, count).Select(id => new Model(id, position, wounds))];
}
