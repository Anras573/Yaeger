namespace WargameTutor.Content;

internal sealed record LessonFile(
    int? FormatVersion,
    string? Id,
    string? Title,
    float[]? Board,
    SceneJson?[]? Scenes
);

internal sealed record SceneJson(
    string? Title,
    PlacementJson?[]? Units,
    int[]? Dice,
    StepJson?[]? Steps
);

internal sealed record PlacementJson(string? Id, string? Unit, string? Side, float[]?[]? Positions);

// One shape for every step type, so that problems are reported by field like everywhere else.
internal sealed record StepJson(
    string? Type,
    string? Text,
    string? Shooter,
    string? Weapon,
    string? OutOfRange,
    string? Friendly,
    string? Stage,
    string? Hint,
    string? Correct,
    string? Incorrect,
    string? None
);
