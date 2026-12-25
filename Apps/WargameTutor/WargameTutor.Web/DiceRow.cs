using System.Collections.Immutable;
using WargameTutor.Rules;

namespace WargameTutor.Web;

/// <summary>The dice of one stage, seen from the attacker's side: does the attack carry on?</summary>
public sealed record DiceRow(ImmutableArray<DiceRow.Die> Dice, string Caption)
{
    public readonly record struct Die(int Value, bool CarriesOn);

    /// <summary>Returns null for a step that has no dice of its own.</summary>
    public static DiceRow? From(AttackStep? step) =>
        step switch
        {
            AttackStep.HitRoll hit => new DiceRow(
                Convert(hit.Dice),
                $"You needed {hit.Needed}+. Faded dice missed."
            ),
            AttackStep.WoundRoll wound => new DiceRow(
                Convert(wound.Dice),
                $"You needed {wound.Needed}+. Faded dice did no harm."
            ),
            // A failed save is good news for the attacker.
            AttackStep.SaveRoll save => new DiceRow(
                [.. save.Dice.Select(die => new Die(die.Value, die.Outcome == SaveOutcome.Failed))],
                save.Needed is { } needed
                    ? $"The enemy needed {needed}+. Faded dice were stopped by armour."
                    : "No roll could save them."
            ),
            _ => null,
        };

    private static ImmutableArray<Die> Convert(ImmutableArray<DieResult> dice) =>
        [.. dice.Select(die => new Die(die.Value, die.Succeeded))];
}
