namespace WargameTutor.Rules.Tests;

public class DiceTests
{
    [Fact]
    public void RandomDice_ShouldRepeatSequence_WhenSeedIsTheSame()
    {
        var first = new RandomDice(42);
        var second = new RandomDice(42);

        var firstRolls = Enumerable.Range(0, 100).Select(_ => first.RollD6()).ToList();
        var secondRolls = Enumerable.Range(0, 100).Select(_ => second.RollD6()).ToList();

        Assert.Equal(firstRolls, secondRolls);
    }

    [Fact]
    public void RandomDice_ShouldRollEveryFaceAndNothingElse()
    {
        var dice = new RandomDice(1);

        var faces = Enumerable.Range(0, 1000).Select(_ => dice.RollD6()).Distinct().Order();

        Assert.Equal([1, 2, 3, 4, 5, 6], faces);
    }

    [Fact]
    public void ScriptedDice_ShouldThrow_WhenExhausted()
    {
        var dice = new ScriptedDice(3);
        dice.RollD6();

        Assert.Throws<InvalidOperationException>(() => dice.RollD6());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void ScriptedDice_ShouldRejectImpossibleValues(int value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptedDice(value));
    }
}
