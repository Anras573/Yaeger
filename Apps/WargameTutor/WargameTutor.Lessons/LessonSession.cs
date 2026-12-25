using System.Collections.Immutable;
using WargameTutor.Content;
using WargameTutor.Rules;

namespace WargameTutor.Lessons;

/// <summary>
/// One player's run through a lesson. The whole attack is resolved when a target is chosen, and its
/// stages are then revealed one at a time.
/// </summary>
public sealed class LessonSession
{
    private static readonly Dictionary<string, string> NoValues = [];

    private readonly Lesson _lesson;
    private readonly IDice _randomDice;
    private readonly int[] _mistakes;

    private int _sceneIndex;
    private int _stepIndex;
    private GameState _state;
    private LessonAttack? _attack;
    private string? _targetId;
    private AttackStage? _revealed;
    private LessonFeedback? _feedback;
    private bool _answered;
    private bool _finished;

    /// <param name="lesson">The lesson to run.</param>
    /// <param name="randomDice">Used by scenes without scripted dice.</param>
    public LessonSession(Lesson lesson, IDice randomDice)
    {
        ArgumentNullException.ThrowIfNull(lesson);
        ArgumentNullException.ThrowIfNull(randomDice);

        _lesson = lesson;
        _randomDice = randomDice;
        _mistakes = new int[lesson.Scenes.Length];
        _state = Scene.CreateState();
        View = CreateView();
    }

    public LessonView View { get; private set; }

    /// <summary>Wrong answers in each scene, including ones corrected after a hint.</summary>
    public ImmutableArray<int> MistakesByScene => [.. _mistakes];

    /// <summary>The units of the current scene, as they were set up.</summary>
    public ImmutableArray<Placement> Placements => Scene.Placements;

    private LessonScene Scene => _lesson.Scenes[_sceneIndex];

    private LessonStep Step => Scene.Steps[_stepIndex];

    /// <summary>Moves on from something the player has read.</summary>
    public void Continue()
    {
        Require(LessonPrompt.Continue);

        if (Step is LessonStep.Roll roll && _attack!.EndsAt(roll.Stage))
            SkipRestOfAttack();
        else
            _stepIndex++;

        _feedback = null;
        _answered = false;
        if (_stepIndex == Scene.Steps.Length)
            StartNextScene();
        else if (Step is LessonStep.Roll next)
            Reveal(next.Stage);

        View = CreateView();
    }

    /// <summary>Answers a <see cref="LessonPrompt.ChooseTarget"/> prompt.</summary>
    /// <exception cref="ArgumentException">There is no such unit.</exception>
    public void ChooseTarget(string unitId)
    {
        Require(LessonPrompt.ChooseTarget);

        var choice = (LessonStep.ChooseTarget)Step;
        var action = new ShootAction(choice.ShooterId, choice.WeaponId, unitId);
        switch (ShootingRules.Validate(_state, action))
        {
            case null:
                IDice dice = Scene.Dice is { } script ? new ScriptedDice(script) : _randomDice;
                _attack = LessonAttack.Resolve(Scene, choice, unitId, _state, dice);
                _targetId = unitId;
                Answer(true, choice.Correct.Format(_attack.GetValues(null)));
                break;
            case IllegalAction.OutOfRange reason:
                var values = LessonAttack.OutOfRangeValues(
                    Scene,
                    choice,
                    unitId,
                    reason.DistanceInches
                );
                RejectAnswer(choice.OutOfRange.Format(values));
                break;
            case IllegalAction.TargetIsFriendly:
                RejectAnswer(choice.Friendly.Format(LessonAttack.ChoiceValues(Scene, choice)));
                break;
            case var reason:
                throw new InvalidOperationException($"Unexpected reason: {reason}.");
        }

        View = CreateView();
    }

    /// <summary>Answers a <see cref="LessonPrompt.Predict"/> prompt.</summary>
    /// <param name="needed">The lowest roll that succeeds, or null for "impossible".</param>
    public void Predict(int? needed)
    {
        Require(LessonPrompt.Predict);

        var predict = (LessonStep.Predict)Step;
        var values = _attack!.GetValues(_revealed);
        var alreadyHinted = _feedback is not null;
        if (needed == _attack.GetNeeded(predict.Stage))
        {
            Answer(true, predict.Correct.Format(values));
        }
        else if (predict.Hint is { } hint && !alreadyHinted)
        {
            RejectAnswer(hint.Format(values));
        }
        else
        {
            _mistakes[_sceneIndex]++;
            Answer(false, predict.Incorrect.Format(values));
        }

        View = CreateView();
    }

    private void Require(LessonPrompt prompt)
    {
        if (View.Prompt != prompt)
            throw new InvalidOperationException(
                $"The lesson is waiting for {View.Prompt}, not {prompt}."
            );
    }

    private void Answer(bool isCorrect, string text)
    {
        _feedback = new LessonFeedback(isCorrect, text);
        _answered = true;
    }

    /// <summary>Gives feedback and lets the player answer again.</summary>
    private void RejectAnswer(string text)
    {
        _mistakes[_sceneIndex]++;
        _feedback = new LessonFeedback(false, text);
    }

    private void SkipRestOfAttack()
    {
        while (Step is not LessonStep.Roll { Stage: AttackStage.Damage })
            _stepIndex++;
        _stepIndex++;
        Reveal(AttackStage.Damage);
    }

    private void Reveal(AttackStage stage)
    {
        _revealed = stage;
        if (stage == AttackStage.Damage)
            _state = _attack!.After;
    }

    private void StartNextScene()
    {
        if (_sceneIndex == _lesson.Scenes.Length - 1)
        {
            _finished = true;
            return;
        }

        _sceneIndex++;
        _stepIndex = 0;
        _attack = null;
        _targetId = null;
        _revealed = null;
        _state = Scene.CreateState();
    }

    private LessonView CreateView()
    {
        var choice = Scene.Steps.OfType<LessonStep.ChooseTarget>().Single();
        var weapon = Scene
            .GetPlacement(choice.ShooterId)
            .Unit.Weapons.First(weapon => weapon.Profile.Id == choice.WeaponId)
            .Profile;
        if (_finished)
            return new LessonView(
                Scene.Title,
                LessonPrompt.Finished,
                "",
                null,
                _state,
                null,
                null,
                choice.ShooterId,
                weapon,
                _targetId,
                false,
                false
            );

        var prompt = Step switch
        {
            LessonStep.ChooseTarget when !_answered => LessonPrompt.ChooseTarget,
            LessonStep.Predict when !_answered => LessonPrompt.Predict,
            _ => LessonPrompt.Continue,
        };
        var roll = Step as LessonStep.Roll;
        var attackEnds = roll is not null && _attack!.EndsAt(roll.Stage);
        var rollsNext =
            prompt == LessonPrompt.Continue
            && !attackEnds
            && _stepIndex + 1 < Scene.Steps.Length
            && Scene.Steps[_stepIndex + 1] is LessonStep.Roll { Stage: not AttackStage.Damage };

        var hasHints = Scene.Steps.OfType<LessonStep.Predict>().Any(step => step.Hint is not null);

        return new LessonView(
            Scene.Title,
            prompt,
            GetText(attackEnds),
            _feedback,
            _state,
            roll is null ? null : _attack!.GetStep(roll.Stage),
            roll?.Stage ?? (Step as LessonStep.Predict)?.Stage,
            choice.ShooterId,
            weapon,
            _targetId,
            Step is LessonStep.ChooseTarget && (hasHints || _feedback is not null),
            rollsNext
        );
    }

    private string GetText(bool attackEnds) =>
        Step switch
        {
            LessonStep.ChooseTarget choice => choice.Text.Format(
                LessonAttack.ChoiceValues(Scene, choice)
            ),
            LessonStep.Roll { None: { } none } when attackEnds => none.Format(
                _attack!.GetValues(_revealed)
            ),
            _ => Step.Text.Format(_attack?.GetValues(_revealed) ?? NoValues),
        };
}
