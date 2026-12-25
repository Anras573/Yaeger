using WargameTutor.Content;
using WargameTutor.Rules;

namespace WargameTutor.Lessons.Tests;

/// <summary>Runs the lesson that ships with the app.</summary>
public class LessonSessionTests
{
    [Fact]
    public async Task Session_ShouldWaitForTheRightInput()
    {
        var session = await StartAsync();

        Assert.Equal(LessonPrompt.Continue, session.View.Prompt);
        Assert.Throws<InvalidOperationException>(() => session.Predict(4));
        Assert.Throws<InvalidOperationException>(() => session.ChooseTarget("raiders"));
    }

    [Fact]
    public async Task ChooseTarget_ShouldExplainDistance_WhenOutOfRange()
    {
        var session = await StartAsync();
        session.Continue();

        session.ChooseTarget("shellbacks");

        // 36 inches between centres, less half of a 32 mm base and half of a 40 mm base.
        Assert.False(session.View.Feedback!.IsCorrect);
        Assert.Contains("34.6 inches", session.View.Feedback.Text);
        Assert.Equal(LessonPrompt.ChooseTarget, session.View.Prompt);
        Assert.Equal([1, 0], session.MistakesByScene.AsEnumerable());
    }

    [Fact]
    public async Task ChooseTarget_ShouldAskAgain_WhenFriendly()
    {
        var session = await StartAsync();
        session.Continue();

        session.ChooseTarget("squad");

        Assert.Contains("your own troops", session.View.Feedback!.Text);
        Assert.Equal(LessonPrompt.ChooseTarget, session.View.Prompt);
    }

    [Fact]
    public async Task Predict_ShouldGiveHintAndAskAgain_WhenFirstAnswerIsWrong()
    {
        var session = await AtFirstPredictionAsync();

        session.Predict(6);

        Assert.StartsWith("A plus sign", session.View.Feedback!.Text);
        Assert.Equal(LessonPrompt.Predict, session.View.Prompt);
    }

    [Fact]
    public async Task Predict_ShouldGiveAnswerAndMoveOn_WhenSecondAnswerIsWrong()
    {
        var session = await AtFirstPredictionAsync();
        session.Predict(6);

        session.Predict(5);

        Assert.StartsWith("It is 4+", session.View.Feedback!.Text);
        Assert.False(session.View.Feedback.IsCorrect);
        Assert.Equal(LessonPrompt.Continue, session.View.Prompt);
        Assert.Equal([2, 0], session.MistakesByScene.AsEnumerable());
    }

    [Fact]
    public async Task Predict_ShouldAcceptCorrectAnswerAfterHint()
    {
        var session = await AtFirstPredictionAsync();
        session.Predict(6);

        session.Predict(4);

        Assert.True(session.View.Feedback!.IsCorrect);
        Assert.True(session.View.RollsNext);
    }

    [Fact]
    public async Task GuidedScene_ShouldTellTheScriptedStory()
    {
        var transcript = Play(await StartAsync()).Where(view => view.Roll is not null).Take(4);

        Assert.Equal(
            [
                "5 shots hit and 5 shots missed. The misses are out. Only the hits carry on.",
                "3 hits got through. The others did no harm, so they are out too.",
                "Armour stopped 1 shot. The other 2 got past it.",
                "Last: damage. Each shot that gets past armour takes away 1 wound, and each of these "
                    + "models has only 1. You destroyed 2 models, leaving 3.",
            ],
            transcript.Select(view => view.Text)
        );
    }

    [Fact]
    public async Task State_ShouldShowCasualtiesOnlyOnceDamageIsRevealed()
    {
        var rolls = Play(await StartAsync()).Where(view => view.Roll is not null).Take(4);

        Assert.Equal(
            [5, 5, 5, 3],
            rolls.Select(view => view.State.GetUnit("raiders").Models.Length)
        );
    }

    [Fact]
    public async Task UnaidedScene_ShouldEndAttackEarly_WhenEverythingMisses()
    {
        var session = await StartAsync(new ScriptedDice(Enumerable.Repeat(1, 10)));

        var unaided = Play(session).Where(view => view.SceneTitle == "On your own").ToList();

        var roll = Assert.Single(unaided, view => view.Roll is not null);
        Assert.StartsWith("Every shot missed", roll.Text);
        Assert.False(roll.RollsNext);
        Assert.StartsWith("Your squad hit just as easily", unaided[^2].Text);
    }

    [Fact]
    public async Task UnaidedScene_ShouldEndAttackEarly_WhenEverythingIsSaved()
    {
        // One hit, one wound, one successful save.
        var session = await StartAsync(new ScriptedDice(6, 1, 1, 1, 1, 1, 1, 1, 1, 1, 6, 6));

        var last = Play(session).Last(view => view.Roll is not null);

        Assert.StartsWith("Their armour stopped everything", last.Text);
        Assert.Equal(3, last.State.GetUnit("shellbacks").Models.Length);
    }

    [Fact]
    public async Task RollsNext_ShouldBeFalse_BeforeDamage()
    {
        // Damage is applied, not rolled.
        var saves = Play(await StartAsync()).First(view => view.Roll is AttackStep.SaveRoll);

        Assert.False(saves.RollsNext);
    }

    [Fact]
    public async Task ShowRange_ShouldWaitForAnAnswer_WhenSceneHasNoHints()
    {
        var views = Play(await StartAsync()).ToList();

        var questions = views.Where(view =>
            view is { Prompt: LessonPrompt.ChooseTarget, Feedback: null }
        );
        var answers = views.Where(view =>
            view is { Prompt: LessonPrompt.Continue, Feedback: not null, Stage: null }
        );
        Assert.Equal([true, false], questions.Select(view => view.ShowRange));
        Assert.Equal([true, true], answers.Select(view => view.ShowRange));
    }

    [Fact]
    public async Task UnaidedScene_ShouldNotGiveHints()
    {
        var session = await StartAsync();
        while (session.View is not { SceneTitle: "On your own", Prompt: LessonPrompt.Predict })
            Answer(session);

        session.Predict(2);

        Assert.StartsWith("It is 4+", session.View.Feedback!.Text);
        Assert.Equal([0, 1], session.MistakesByScene.AsEnumerable());
    }

    [Fact]
    public async Task Lesson_ShouldFinishWithoutMistakes_WhateverTheDice()
    {
        var lesson = await LoadLessonAsync();

        for (var seed = 0; seed < 500; seed++)
        {
            var session = new LessonSession(lesson, new RandomDice(seed));
            var views = Play(session);

            Assert.Equal(LessonPrompt.Finished, views[^1].Prompt);
            Assert.Equal([0, 0], session.MistakesByScene.AsEnumerable());
        }
    }

    /// <summary>Plays to the end with correct answers and returns every view on the way.</summary>
    private static List<LessonView> Play(LessonSession session)
    {
        var views = new List<LessonView> { session.View };
        while (session.View.Prompt != LessonPrompt.Finished)
        {
            Answer(session);
            views.Add(session.View);
            Assert.True(views.Count < 100, "The lesson does not end.");
        }

        return views;
    }

    // The answers are written out rather than computed, so that the lesson is checked against them.
    private static void Answer(LessonSession session)
    {
        var guided = session.View.SceneTitle == "Guided attack";
        switch (session.View.Prompt)
        {
            case LessonPrompt.ChooseTarget:
                session.ChooseTarget(guided ? "raiders" : "shellbacks");
                break;
            case LessonPrompt.Predict:
                session.Predict(
                    session.View.Stage switch
                    {
                        AttackStage.Hit => 4,
                        AttackStage.Wound => guided ? 3 : 5,
                        _ => guided ? 6 : 4,
                    }
                );
                break;
            default:
                session.Continue();
                break;
        }
    }

    private static async Task<LessonSession> AtFirstPredictionAsync()
    {
        var session = await StartAsync();
        session.Continue();
        session.ChooseTarget("raiders");
        session.Continue();
        return session;
    }

    private static async Task<LessonSession> StartAsync(IDice? dice = null) =>
        new(await LoadLessonAsync(), dice ?? new RandomDice(1));

    private static async Task<Lesson> LoadLessonAsync()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Packs", "training");
        var result = await PackLoader.LoadAsync(
            async (path, token) => await File.ReadAllTextAsync(Path.Combine(root, path), token)
        );
        return Assert.Single(Assert.IsType<PackLoadResult.Loaded>(result).Pack.Lessons);
    }
}
