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
/// <param name="PredictStage">The roll being asked about, if this moment asks for a prediction.</param>
/// <param name="RollsNext">Whether continuing will reveal dice, so the button can say so.</param>
public sealed record LessonView(
    string SceneTitle,
    LessonPrompt Prompt,
    string Text,
    LessonFeedback? Feedback,
    GameState State,
    AttackStep? Roll,
    AttackStage? PredictStage,
    bool RollsNext
);
