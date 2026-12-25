using WargameTutor.Content;
using WargameTutor.Rules;

namespace WargameTutor.Lessons;

/// <summary>What the lesson is waiting for.</summary>
public enum LessonPrompt
{
    Continue,
    ChooseTarget,
    Predict,
    Finished,
}

public sealed record LessonFeedback(bool IsCorrect, string Text);

/// <summary>Everything needed to draw the current moment of a lesson.</summary>
/// <param name="State">The battlefield. Casualties appear only once damage has been revealed.</param>
/// <param name="Roll">The dice being shown, if this moment reveals any.</param>
/// <param name="Stage">The stage being predicted or revealed, if any.</param>
/// <param name="TargetId">The unit being shot at, once chosen.</param>
/// <param name="ShowRange">
/// True when the weapon's range may be drawn: up front in a scene with hints, otherwise only once the player
/// has answered, because it gives the answer away.
/// </param>
/// <param name="RollsNext">Whether continuing will reveal dice, so the button can say so.</param>
public sealed record LessonView(
    string SceneTitle,
    LessonPrompt Prompt,
    string Text,
    LessonFeedback? Feedback,
    GameState State,
    AttackStep? Roll,
    AttackStage? Stage,
    string ShooterId,
    WeaponProfile Weapon,
    string? TargetId,
    bool ShowRange,
    bool RollsNext
);
