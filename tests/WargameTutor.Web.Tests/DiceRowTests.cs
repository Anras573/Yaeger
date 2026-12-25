using WargameTutor.Rules;

namespace WargameTutor.Web.Tests;

public class DiceRowTests
{
    [Fact]
    public void From_ShouldKeepFailedSaves_BecauseTheAttackCarriesOn()
    {
        var step = new AttackStep.SaveRoll(
            4,
            4,
            0,
            null,
            [
                new SaveResult(2, 2, SaveOutcome.Failed),
                new SaveResult(5, 5, SaveOutcome.SavedByArmour),
            ]
        );

        var row = DiceRow.From(step)!;

        Assert.Equal([true, false], row.Dice.Select(die => die.CarriesOn));
    }

    [Fact]
    public void From_ShouldReturnNull_WhenStepHasNoDice()
    {
        Assert.Null(DiceRow.From(new AttackStep.InflictDamage(1, [], 0)));
        Assert.Null(DiceRow.From(null));
    }
}
