using System.Collections.Immutable;
using System.Numerics;
using WargameTutor.Rules;

namespace WargameTutor.Content;

/// <summary>A validated lesson. <paramref name="Board"/> is the battlefield size in inches.</summary>
public sealed record Lesson(
    string Id,
    string Title,
    Vector2 Board,
    ImmutableArray<LessonScene> Scenes
);

/// <summary>One attack, with its own battlefield setup.</summary>
/// <param name="Dice">The scripted rolls, or null to roll randomly.</param>
public sealed record LessonScene(
    string Title,
    ImmutableArray<Placement> Placements,
    ImmutableArray<int>? Dice,
    ImmutableArray<LessonStep> Steps
)
{
    public GameState CreateState() =>
        new([
            .. Placements.Select(placement =>
                placement.Unit.Deploy(placement.Id, placement.Side, placement.Positions)
            ),
        ]);

    public Placement GetPlacement(string id) =>
        Placements.FirstOrDefault(placement => placement.Id == id)
        ?? throw new ArgumentException($"There is no unit '{id}' in this scene.", nameof(id));
}

public sealed record Placement(
    string Id,
    UnitDefinition Unit,
    Side Side,
    ImmutableArray<Vector2> Positions
);

/// <summary>The stages of an attack that a lesson reveals one at a time.</summary>
public enum AttackStage
{
    Hit,
    Wound,
    Save,
    Damage,
}

public abstract record LessonStep(LessonText Text)
{
    /// <summary>Something to read.</summary>
    public sealed record Explain(LessonText Text) : LessonStep(Text);

    /// <summary>The player picks a target. The loader guarantees that exactly one is legal.</summary>
    public sealed record ChooseTarget(
        LessonText Text,
        string ShooterId,
        string WeaponId,
        LessonText Correct,
        LessonText OutOfRange,
        LessonText Friendly
    ) : LessonStep(Text);

    /// <summary>The player says which roll is needed.</summary>
    /// <param name="Hint">Shown after a first wrong answer. Without one, the answer is given at once.</param>
    public sealed record Predict(
        LessonText Text,
        AttackStage Stage,
        LessonText? Hint,
        LessonText Correct,
        LessonText Incorrect
    ) : LessonStep(Text);

    /// <summary>The dice of one stage are revealed.</summary>
    /// <param name="None">Replaces the text when nothing carries on, which ends the attack.</param>
    public sealed record Roll(LessonText Text, AttackStage Stage, LessonText? None)
        : LessonStep(Text);
}
