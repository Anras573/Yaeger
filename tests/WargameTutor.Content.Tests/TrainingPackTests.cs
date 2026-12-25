using System.Collections.Immutable;
using System.Numerics;
using WargameTutor.Rules;

namespace WargameTutor.Content.Tests;

/// <summary>Checks the pack that ships with the app, including the numbers lesson one relies on.</summary>
public class TrainingPackTests
{
    [Theory]
    [InlineData("raiders", 3, 6)]
    [InlineData("shellbacks", 5, 4)]
    public async Task MilitiaRifle_ShouldNeedTheNumbersLessonOneTeaches(
        string targetId,
        int neededToWound,
        int neededToSave
    )
    {
        var pack = await LoadAsync();
        var rifle = Assert.Single(Unit(pack, "militia").Weapons).Profile;
        var target = Unit(pack, targetId).Profile;

        Assert.Equal(neededToWound, ShootingRules.NeededToWound(rifle.Strength, target.Toughness));
        Assert.Equal(neededToSave, ShootingRules.NeededToSave(target, rifle.ArmourPenetration));
    }

    [Fact]
    public async Task DeployedUnits_ShouldResolveAnAttack()
    {
        var pack = await LoadAsync();
        var state = new GameState([
            Unit(pack, "militia").Deploy("player", Side.Player, Line(5, 0f)),
            Unit(pack, "raiders").Deploy("enemy", Side.Opponent, Line(5, 12f)),
        ]);

        // Ten attacks: one hit, one wound, one failed save.
        var dice = new ScriptedDice(6, 1, 1, 1, 1, 1, 1, 1, 1, 1, 6, 1);
        var result = ShootingRules.Resolve(
            state,
            new ShootAction("player", "rifle", "enemy"),
            dice
        );

        var resolved = Assert.IsType<ActionResult.Resolved>(result);
        Assert.Equal(4, resolved.State.GetUnit("enemy").Models.Length);
    }

    private static async Task<Pack> LoadAsync()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Packs", "training");
        var result = await PackLoader.LoadAsync(
            async (path, token) => await File.ReadAllTextAsync(Path.Combine(root, path), token)
        );
        return Assert.IsType<PackLoadResult.Loaded>(result).Pack;
    }

    private static UnitDefinition Unit(Pack pack, string id) =>
        Assert.Single(pack.Units, unit => unit.Id == id);

    private static ImmutableArray<Vector2> Line(int count, float x) =>
        [.. Enumerable.Range(0, count).Select(i => new Vector2(x, i * 2f))];
}
