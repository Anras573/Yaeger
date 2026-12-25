using System.Collections.Immutable;
using System.Numerics;
using WargameTutor.Rules;

namespace WargameTutor.Content;

/// <summary>
/// Validates a lesson file, including playing through its attacks, so that a lesson which loads can
/// always be finished.
/// </summary>
internal sealed class LessonBuilder(
    FileValidator validator,
    List<ContentError> errors,
    IReadOnlyCollection<UnitDefinition> units
)
{
    private const float MaxBoardInches = 200f;
    private static readonly Dictionary<string, string> NoValues = [];

    public Lesson? Build(LessonFile file)
    {
        var errorsBefore = errors.Count;

        validator.Version(file.FormatVersion);
        var id = validator.Text(file.Id, "$.id");
        var title = validator.Text(file.Title, "$.title");
        var board = BuildBoard(file.Board);
        var scenes = ImmutableArray.CreateBuilder<LessonScene>();

        if (file.Scenes is null or [])
            validator.Add("$.scenes", "must contain at least one scene");

        for (var i = 0; i < (file.Scenes?.Length ?? 0); i++)
        {
            var field = $"$.scenes[{i}]";
            if (file.Scenes![i] is not { } scene)
                validator.Add(field, "is required");
            else if (BuildScene(scene, field, board) is { } built)
                scenes.Add(built);
        }

        return errors.Count == errorsBefore
            ? new Lesson(id, title, board, scenes.ToImmutable())
            : null;
    }

    private Vector2 BuildBoard(float[]? board)
    {
        if (
            board is [var width, var height]
            && width is > 0f and <= MaxBoardInches
            && height is > 0f and <= MaxBoardInches
        )
            return new Vector2(width, height);

        validator.Add(
            "$.board",
            $"must be [width, height] in inches, each above 0 and at most {MaxBoardInches}"
        );
        return new Vector2(MaxBoardInches);
    }

    private LessonScene? BuildScene(SceneJson json, string field, Vector2 board)
    {
        var errorsBefore = errors.Count;

        var title = validator.Text(json.Title, $"{field}.title");
        var placements = BuildPlacements(json.Units, $"{field}.units", board);
        ValidateDice(json.Dice, $"{field}.dice");
        var steps = BuildSteps(json, $"{field}.steps");
        ValidateOrder(steps, $"{field}.steps");

        // The attack can only be played through once everything it is made of is sound.
        if (errors.Count > errorsBefore)
            return null;

        var scene = new LessonScene(
            title,
            placements,
            json.Dice is null ? null : [.. json.Dice],
            steps
        );
        ValidateAttack(scene, field);
        return errors.Count == errorsBefore ? scene : null;
    }

    private ImmutableArray<Placement> BuildPlacements(
        PlacementJson?[]? json,
        string field,
        Vector2 board
    )
    {
        var placements = ImmutableArray.CreateBuilder<Placement>();
        if (json is null or [])
        {
            validator.Add(field, "must place at least one unit");
            return [];
        }

        var ids = new HashSet<string>();
        for (var i = 0; i < json.Length; i++)
        {
            var unitField = $"{field}[{i}]";
            if (json[i] is not { } placement)
            {
                validator.Add(unitField, "is required");
                continue;
            }

            var id = validator.Text(placement.Id, $"{unitField}.id");
            validator.Unique(id, ids, $"{unitField}.id");
            var side = BuildSide(placement.Side, $"{unitField}.side");
            var unitId = validator.Text(placement.Unit, $"{unitField}.unit");
            var unit = units.FirstOrDefault(unit => unit.Id == unitId);
            if (unit is null)
            {
                if (unitId.Length > 0)
                    validator.Add($"{unitField}.unit", $"there is no unit '{unitId}' in this pack");
                continue;
            }

            var positions = BuildPositions(
                placement.Positions,
                $"{unitField}.positions",
                unit.ModelCount,
                board
            );
            placements.Add(new Placement(id, unit, side, positions));
        }

        return placements.ToImmutable();
    }

    private Side BuildSide(string? side, string field)
    {
        switch (side)
        {
            case "player":
                return Side.Player;
            case "opponent":
                return Side.Opponent;
            default:
                validator.Add(field, "must be 'player' or 'opponent'");
                return default;
        }
    }

    private ImmutableArray<Vector2> BuildPositions(
        float[]?[]? json,
        string field,
        int count,
        Vector2 board
    )
    {
        if (json?.Length != count)
        {
            validator.Add(field, $"must list {count} positions, one for each model");
            return [];
        }

        var positions = ImmutableArray.CreateBuilder<Vector2>(count);
        for (var i = 0; i < count; i++)
        {
            if (json[i] is [var x, var y] && x >= 0 && x <= board.X && y >= 0 && y <= board.Y)
                positions.Add(new Vector2(x, y));
            else
                validator.Add($"{field}[{i}]", "must be [x, y] in inches, on the board");
        }

        return positions.ToImmutable();
    }

    private void ValidateDice(int[]? dice, string field)
    {
        for (var i = 0; i < (dice?.Length ?? 0); i++)
            validator.Number(dice![i], $"{field}[{i}]", 1, 6);
    }

    private ImmutableArray<LessonStep> BuildSteps(SceneJson scene, string field)
    {
        var steps = ImmutableArray.CreateBuilder<LessonStep>();
        for (var i = 0; i < (scene.Steps?.Length ?? 0); i++)
        {
            var stepField = $"{field}[{i}]";
            if (scene.Steps![i] is not { } step)
                validator.Add(stepField, "is required");
            else if (BuildStep(step, stepField, isRandom: scene.Dice is null) is { } built)
                steps.Add(built);
        }

        return steps.ToImmutable();
    }

    private LessonStep? BuildStep(StepJson json, string field, bool isRandom)
    {
        var text = Template(json.Text, $"{field}.text");
        switch (json.Type)
        {
            case "explain":
                return new LessonStep.Explain(text);
            case "choose":
                return new LessonStep.ChooseTarget(
                    text,
                    validator.Text(json.Shooter, $"{field}.shooter"),
                    validator.Text(json.Weapon, $"{field}.weapon"),
                    Template(json.Correct, $"{field}.correct"),
                    Template(json.OutOfRange, $"{field}.outOfRange"),
                    Template(json.Friendly, $"{field}.friendly")
                );
            case "predict":
                return new LessonStep.Predict(
                    text,
                    BuildStage(json.Stage, $"{field}.stage", allowDamage: false),
                    json.Hint is null ? null : Template(json.Hint, $"{field}.hint"),
                    Template(json.Correct, $"{field}.correct"),
                    Template(json.Incorrect, $"{field}.incorrect")
                );
            case "roll":
                var stage = BuildStage(json.Stage, $"{field}.stage", allowDamage: true);
                // Random dice can end the attack early, so there must be wording for it.
                var needsNone = isRandom && stage != AttackStage.Damage;
                return new LessonStep.Roll(
                    text,
                    stage,
                    json.None is null && !needsNone ? null : Template(json.None, $"{field}.none")
                );
            default:
                validator.Add($"{field}.type", "must be 'explain', 'choose', 'predict' or 'roll'");
                return null;
        }
    }

    private AttackStage BuildStage(string? stage, string field, bool allowDamage)
    {
        switch (stage)
        {
            case "hit":
                return AttackStage.Hit;
            case "wound":
                return AttackStage.Wound;
            case "save":
                return AttackStage.Save;
            case "damage" when allowDamage:
                return AttackStage.Damage;
            default:
                validator.Add(
                    field,
                    allowDamage
                        ? "must be 'hit', 'wound', 'save' or 'damage'"
                        : "must be 'hit', 'wound' or 'save'"
                );
                return default;
        }
    }

    private LessonText Template(string? value, string field)
    {
        var text = validator.Text(value, field);
        if (LessonText.TryParse(text) is { } template)
            return template;

        validator.Add(field, "has a '{' or '}' that is not part of a placeholder");
        return LessonText.TryParse("")!;
    }

    // A scene is one attack: choose a target, then roll each stage once and in order. Each stage may be
    // predicted once, just before it is rolled.
    private void ValidateOrder(ImmutableArray<LessonStep> steps, string field)
    {
        var chosen = false;
        var predicted = false;
        var next = AttackStage.Hit;

        for (var i = 0; i < steps.Length; i++)
        {
            var valid = steps[i] switch
            {
                LessonStep.ChooseTarget => !chosen,
                LessonStep.Predict predict => chosen && !predicted && predict.Stage == next,
                LessonStep.Roll roll => chosen && roll.Stage == next,
                _ => true,
            };
            if (!valid)
            {
                validator.Add(
                    $"{field}[{i}]",
                    "is out of order: choose once, then roll hit, wound, save and damage once each, "
                        + "with at most one prediction before each roll"
                );
                return;
            }

            chosen |= steps[i] is LessonStep.ChooseTarget;
            predicted = steps[i] switch
            {
                LessonStep.Predict => true,
                LessonStep.Roll => false,
                _ => predicted,
            };
            if (steps[i] is LessonStep.Roll)
                next++;
        }

        if (next <= AttackStage.Damage)
            validator.Add(field, "must choose a target and then roll hit, wound, save and damage");
    }

    private void ValidateAttack(LessonScene scene, string field)
    {
        var choice = scene.Steps.OfType<LessonStep.ChooseTarget>().Single();
        var choiceField = $"{field}.steps[{scene.Steps.IndexOf(choice)}]";
        var shooter = scene.Placements.FirstOrDefault(unit => unit.Id == choice.ShooterId);
        if (shooter is not { Side: Side.Player })
        {
            validator.Add($"{choiceField}.shooter", "must be one of the player's units");
            return;
        }

        if (shooter.Unit.Weapons.All(weapon => weapon.Profile.Id != choice.WeaponId))
        {
            validator.Add($"{choiceField}.weapon", $"'{shooter.Id}' has no such weapon");
            return;
        }

        var state = scene.CreateState();
        var legal = scene
            .Placements.Where(target =>
                ShootingRules.Validate(
                    state,
                    new ShootAction(shooter.Id, choice.WeaponId, target.Id)
                )
                    is null
            )
            .ToList();
        if (legal is not [var target])
        {
            validator.Add(
                choiceField,
                $"must have exactly one legal target, but has {legal.Count}"
            );
            return;
        }

        if (PlayAttack(scene, choice, target.Id, state, $"{field}.dice") is { } attack)
            ValidatePlaceholders(scene, choice, attack, target.Id, $"{field}.steps");
    }

    private LessonAttack? PlayAttack(
        LessonScene scene,
        LessonStep.ChooseTarget choice,
        string targetId,
        GameState state,
        string field
    )
    {
        // Any seed will do for a random scene: only the names of the values are checked.
        if (scene.Dice is not { } script)
            return LessonAttack.Resolve(scene, choice, targetId, state, new RandomDice(0));

        var dice = new ScriptedDice(script);
        LessonAttack attack;
        try
        {
            attack = LessonAttack.Resolve(scene, choice, targetId, state, dice);
        }
        catch (InvalidOperationException)
        {
            validator.Add(field, "runs out before the attack is finished");
            return null;
        }

        if (
            attack.EndsAt(AttackStage.Hit)
            || attack.EndsAt(AttackStage.Wound)
            || attack.EndsAt(AttackStage.Save)
        )
            validator.Add(field, "must let at least one attack through to the damage stage");
        else if (dice.Remaining > 0)
            validator.Add(field, $"has {dice.Remaining} more than the attack uses");

        return attack;
    }

    private void ValidatePlaceholders(
        LessonScene scene,
        LessonStep.ChooseTarget choice,
        LessonAttack attack,
        string targetId,
        string field
    )
    {
        var values = NoValues;
        for (var i = 0; i < scene.Steps.Length; i++)
        {
            var stepField = $"{field}[{i}]";
            switch (scene.Steps[i])
            {
                case LessonStep.ChooseTarget:
                    var choiceValues = LessonAttack.ChoiceValues(scene, choice);
                    Check(choice.Text, choiceValues, $"{stepField}.text");
                    Check(choice.Friendly, choiceValues, $"{stepField}.friendly");
                    Check(
                        choice.OutOfRange,
                        LessonAttack.OutOfRangeValues(scene, choice, targetId, 0f),
                        $"{stepField}.outOfRange"
                    );
                    values = attack.GetValues(null);
                    Check(choice.Correct, values, $"{stepField}.correct");
                    break;
                case LessonStep.Predict predict:
                    Check(predict.Text, values, $"{stepField}.text");
                    Check(predict.Hint, values, $"{stepField}.hint");
                    Check(predict.Correct, values, $"{stepField}.correct");
                    Check(predict.Incorrect, values, $"{stepField}.incorrect");
                    break;
                case LessonStep.Roll roll:
                    values = attack.GetValues(roll.Stage);
                    Check(roll.Text, values, $"{stepField}.text");
                    Check(roll.None, values, $"{stepField}.none");
                    break;
                case var step:
                    Check(step.Text, values, $"{stepField}.text");
                    break;
            }
        }
    }

    private void Check(LessonText? text, Dictionary<string, string> values, string field)
    {
        foreach (var name in text?.Placeholders.Where(name => !values.ContainsKey(name)) ?? [])
            validator.Add(field, $"'{name}' is not a value that is known at this point");
    }
}
