using System.Collections.Immutable;
using System.Numerics;
using WargameTutor.Content;
using WargameTutor.Lessons;
using WargameTutor.Rules;
using Yaeger.Browser;
using Yaeger.Graphics;
using Yaeger.Platform;

namespace WargameTutor.Web.Board;

/// <summary>Draws the battlefield. One world unit is one inch.</summary>
public sealed class BoardRenderer
{
    private const string DiscTexture = "textures/disc.png";
    public const int GridInches = 6;
    private const int LabelFontSize = 15;
    private const float LabelWidth = 400f;

    private static readonly FontHandle LabelFont = new("sans-serif");
    private static readonly Vector4 Table = new(0.17f, 0.27f, 0.23f, 1f);
    private static readonly Vector4 Grid = new(1f, 1f, 1f, 0.07f);
    private static readonly Vector4 Player = new(0.36f, 0.68f, 0.95f, 1f);
    private static readonly Vector4 Opponent = new(0.95f, 0.56f, 0.32f, 1f);
    private static readonly Vector4 Highlight = new(1f, 0.93f, 0.6f, 1f);
    private static readonly Vector4 Dark = new(0.07f, 0.11f, 0.1f, 1f);

    private readonly BrowserRenderSurface _viewport;
    private readonly IRenderSurface _surface;
    private readonly BrowserTextRenderSurface _text;

    // The outline takes many distance checks, so it is kept until the shooting unit changes.
    private Unit? _rangeShooter;
    private ImmutableArray<(Vector2 From, Vector2 To)> _rangeOutline = [];

    public BoardRenderer(BrowserRenderSurface surface, BrowserTextRenderSurface text)
    {
        _viewport = surface;
        _surface = surface;
        _text = text;
        _viewport.ClearColor = Table;
        _text.Options = new TextLayoutOptions(LabelWidth, TextAlignment.Center);
    }

    public static IReadOnlyList<string> TexturePaths { get; } = [DiscTexture];

    public void Draw(
        Vector2 board,
        ImmutableArray<Placement> placements,
        LessonView view,
        string? hoveredUnitId
    )
    {
        _surface.BeginFrame();
        _surface.SetCamera(BoardGeometry.ViewProjection(board, _viewport.Size));

        DrawGrid(board);
        if (view.ShowRange)
            DrawRange(view);
        foreach (var placement in placements)
        {
            var isHighlighted = placement.Id == view.TargetId || placement.Id == hoveredUnitId;
            DrawUnit(placement, view.State.GetUnit(placement.Id), isHighlighted);
            DrawLabel(placement, board);
        }

        _surface.EndFrame();
    }

    private void DrawGrid(Vector2 board)
    {
        for (float x = GridInches; x < board.X; x += GridInches)
            _surface.SubmitLine(new Vector2(x, 0f), new Vector2(x, board.Y), 0.06f, Grid);
        for (float y = GridInches; y < board.Y; y += GridInches)
            _surface.SubmitLine(new Vector2(0f, y), new Vector2(board.X, y), 0.06f, Grid);
    }

    // Range is measured between the edges of bases, so a target is in range when its base touches this line.
    private void DrawRange(LessonView view)
    {
        var shooter = view.State.GetUnit(view.ShooterId);
        if (!ReferenceEquals(shooter, _rangeShooter))
        {
            var radius = view.Weapon.RangeInches + shooter.Profile.BaseRadiusInches;
            var centres = shooter.Models.Select(model => model.Position).ToList();
            _rangeOutline = [.. BoardGeometry.Outline(centres, radius, 720)];
            _rangeShooter = shooter;
        }

        foreach (var (from, to) in _rangeOutline)
            _surface.SubmitLine(from, to, 0.15f, Highlight);
    }

    private void DrawUnit(Placement placement, Unit unit, bool isHighlighted)
    {
        var radius = placement.Unit.Profile.BaseRadiusInches;
        var colour = placement.Side == Side.Player ? Player : Opponent;

        for (var i = 0; i < placement.Positions.Length; i++)
        {
            // Deployment numbers models from 1, in position order.
            var model = unit.Models.FirstOrDefault(model => model.Id == i + 1);
            var position = placement.Positions[i];
            if (model is null)
            {
                DrawCasualty(position, radius);
                continue;
            }

            if (isHighlighted)
                DrawDisc(position, radius + 0.25f, Highlight);
            DrawDisc(position, radius, Dark);
            DrawDisc(position, radius - 0.1f, colour);
            if (unit.Profile.Wounds > 1)
                DrawWounds(position, model.WoundsRemaining, unit.Profile.Wounds);
        }
    }

    private void DrawCasualty(Vector2 position, float radius)
    {
        DrawDisc(position, radius, Dark with { W = 0.5f });
        var arm = new Vector2(radius, radius) * 0.6f;
        var otherArm = arm with { X = -arm.X };
        var colour = Opponent with { W = 0.6f };
        _surface.SubmitLine(position - arm, position + arm, 0.14f, colour);
        _surface.SubmitLine(position - otherArm, position + otherArm, 0.14f, colour);
    }

    /// <summary>One dot per wound: filled if the model still has it.</summary>
    private void DrawWounds(Vector2 position, int remaining, int total)
    {
        const float spacing = 0.5f;
        for (var i = 0; i < total; i++)
        {
            var offset = new Vector2((i - (total - 1) / 2f) * spacing, 0f);
            DrawDisc(position + offset, 0.19f, Dark);
            if (i >= remaining)
                DrawDisc(position + offset, 0.12f, Opponent);
        }
    }

    private void DrawLabel(Placement placement, Vector2 board)
    {
        // Text is laid out in CSS pixels, so this keeps it the same size at every canvas size.
        var inchesPerPixel = board.X / MathF.Max(_viewport.Size.X, 1f);
        var width = LabelWidth * inchesPerPixel;
        var top = placement.Positions.Max(position => position.Y);
        var centre = placement.Positions.Average(position => position.X);
        // Keep the label of a unit near the edge on the board.
        var halfText = placement.Unit.Name.Length * LabelFontSize * 0.3f * inchesPerPixel;
        centre = Math.Clamp(
            centre,
            MathF.Min(halfText, board.X / 2f),
            MathF.Max(board.X - halfText, board.X / 2f)
        );

        _text.DrawText(
            placement.Unit.Name,
            Matrix4x4.CreateScale(inchesPerPixel)
                * Matrix4x4.CreateTranslation(
                    centre - width / 2f,
                    top + placement.Unit.Profile.BaseRadiusInches + 0.6f,
                    0f
                ),
            LabelFont,
            LabelFontSize,
            Color.White
        );
    }

    private void DrawDisc(Vector2 centre, float radius, Vector4 colour) =>
        _surface.SubmitQuad(
            Matrix4x4.CreateScale(radius * 2f, radius * 2f, 1f)
                * Matrix4x4.CreateTranslation(centre.X, centre.Y, 0f),
            DiscTexture,
            colour
        );
}
