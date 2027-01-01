using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Yaeger.ECS;
using Yaeger.Graphics;
using Yaeger.Physics.Components;
using Yaeger.Physics.Systems;

namespace Yaeger.Physics;

/// <summary>
/// Describes, for a debug dump, what touched in the last physics update and what happened to each
/// contact, plus the pairs that overlap without one. Those explain "it falls through", which a list
/// of contacts alone can't.
/// </summary>
internal sealed class PhysicsInspection
{
    // Resting contacts can overlap by a rounding error, which is not worth reporting.
    private const float MinOverlap = 0.001f;

    private readonly World _world;
    private readonly PhysicsWorld2D? _physics;
    private readonly CharacterControllerSystem? _controllers;
    private readonly List<(Entity A, Entity B, string Reason)> _ignoredOverlaps;

    /// <param name="world">The world that both systems simulate.</param>
    /// <param name="physics">The physics world, or <c>null</c> if the game has none.</param>
    /// <param name="controllers">The character controllers, or <c>null</c> if the game has none.</param>
    internal PhysicsInspection(
        World world,
        PhysicsWorld2D? physics,
        CharacterControllerSystem? controllers
    )
    {
        ArgumentNullException.ThrowIfNull(world);

        _world = world;
        _physics = physics;
        _controllers = controllers;
        _ignoredOverlaps = FindIgnoredOverlaps();
    }

    /// <summary>Writes everything as JSON, one contact or pair per line.</summary>
    internal string Serialize()
    {
        var sections = new List<(string Name, IEnumerable<JsonObject> Entries)>();
        if (_physics is not null)
            sections.Add(("contacts", _physics.Manifolds.Select(DescribeContact)));
        if (_controllers is not null)
        {
            sections.Add(("controllerContacts", _controllers.Contacts.Select(DescribeContact)));
            sections.Add(
                ("controllerTriggers", _controllers.ActiveTriggers.Select(DescribeTrigger))
            );
        }
        sections.Add(("overlapsWithoutContact", _ignoredOverlaps.Select(DescribeOverlap)));

        var json = new StringBuilder("{");
        if (_physics is not null)
            AppendGravity("gravity", _physics.Gravity);
        if (_controllers is not null)
            AppendGravity("controllerGravity", _controllers.Gravity);
        for (var i = 0; i < sections.Count; i++)
        {
            var (name, entries) = sections[i];
            var lines = entries.Select(entry => entry.ToJsonString(WorldDump.JsonOptions)).ToList();
            json.Append(i == 0 ? "\n\"" : ",\n\"").Append(name).Append("\": [");
            if (lines.Count > 0)
                json.Append('\n').AppendJoin(",\n", lines).Append('\n');
            json.Append(']');
        }
        return json.Append("\n}\n").ToString();

        void AppendGravity(string name, Vector2 gravity) =>
            json.Append("\n\"")
                .Append(name)
                .Append("\": ")
                .Append(WorldDump.WriteVector(gravity).ToJsonString(WorldDump.JsonOptions))
                .Append(',');
    }

    /// <summary>Counts for the summary, one line per kind.</summary>
    internal IReadOnlyList<string> Summarize()
    {
        var lines = new List<string>();
        if (_physics is not null)
        {
            var outcomes = Enumerable
                .Range(0, _physics.Manifolds.Count)
                .GroupBy(GetOutcome)
                .OrderByDescending(group => group.Count())
                .Select(group => $"{group.Count()} {group.Key}");
            var breakdown = string.Join(", ", outcomes);
            lines.Add(
                $"{_physics.Manifolds.Count} contacts in the last step"
                    + (breakdown.Length > 0 ? $": {breakdown}" : "")
            );
        }
        if (_controllers is not null)
        {
            lines.Add(
                $"{_controllers.Contacts.Count} character controller contacts, "
                    + $"{_controllers.ActiveTriggers.Count} triggers they are inside"
            );
        }
        foreach (var group in _ignoredOverlaps.GroupBy(overlap => overlap.Reason))
            lines.Add($"{group.Count()} overlapping without a contact: {group.Key}");
        return lines;
    }

    private JsonObject DescribeContact(CollisionManifold contact, int index) =>
        new()
        {
            ["a"] = WorldDump.WriteEntity(_world, contact.EntityA),
            ["b"] = WorldDump.WriteEntity(_world, contact.EntityB),
            ["outcome"] = GetOutcome(index),
            ["normal"] = WorldDump.WriteVector(contact.Normal),
            ["penetration"] = WorldDump.WriteFloat(contact.PenetrationDepth),
            ["point"] = WorldDump.WriteVector(contact.ContactPoint),
        };

    private JsonObject DescribeContact(CharacterControllerSystem.Contact contact) =>
        new()
        {
            ["controller"] = WorldDump.WriteEntity(_world, contact.Controller),
            ["other"] = WorldDump.WriteEntity(_world, contact.Other),
            ["normal"] = WorldDump.WriteVector(contact.Normal),
        };

    private JsonObject DescribeTrigger((Entity Controller, Entity Trigger) pair) =>
        new()
        {
            ["controller"] = WorldDump.WriteEntity(_world, pair.Controller),
            ["trigger"] = WorldDump.WriteEntity(_world, pair.Trigger),
        };

    private JsonObject DescribeOverlap((Entity A, Entity B, string Reason) overlap) =>
        new()
        {
            ["a"] = WorldDump.WriteEntity(_world, overlap.A),
            ["b"] = WorldDump.WriteEntity(_world, overlap.B),
            ["reason"] = overlap.Reason,
        };

    // A crash while resolving leaves contacts that no outcome was recorded for.
    private string GetOutcome(int index) =>
        index < _physics!.ContactOutcomes.Count
            ? _physics.ContactOutcomes[index].ToString()
            : "Unknown";

    private List<(Entity, Entity, string)> FindIgnoredOverlaps()
    {
        var touching = new HashSet<(Entity, Entity)>();
        foreach (var contact in _physics?.Manifolds ?? [])
            touching.Add(Normalize(contact.EntityA, contact.EntityB));
        foreach (var contact in _controllers?.Contacts ?? [])
            touching.Add(Normalize(contact.Controller, contact.Other));
        foreach (var (controller, trigger) in _controllers?.ActiveTriggers ?? [])
            touching.Add(Normalize(controller, trigger));

        // Sorted by left edge, so each shape is only compared with those starting before it ends.
        var shapes = GetShapes().OrderBy(shape => shape.Center.X - shape.Half.X).ToList();
        var overlaps = new List<(Entity, Entity, string)>();
        for (var i = 0; i < shapes.Count; i++)
        {
            var a = shapes[i];
            for (var j = i + 1; j < shapes.Count; j++)
            {
                var b = shapes[j];
                if (b.Center.X - b.Half.X >= a.Center.X + a.Half.X)
                    break;
                if (
                    a.Entity != b.Entity
                    && Overlap(a, b)
                    && !touching.Contains(Normalize(a.Entity, b.Entity))
                    && GetReason(a, b) is { } reason
                )
                    overlaps.Add((a.Entity, b.Entity, reason));
            }
        }
        return overlaps;
    }

    private IEnumerable<Shape> GetShapes()
    {
        foreach (var (entity, box, transform) in _world.Query<BoxCollider2D, Transform2D>())
        {
            yield return new Shape(entity, ShapeKind.Box, transform.Position + box.Offset)
            {
                Half = box.HalfSize,
                Layer = box.Layer,
                CollidesWith = box.CollidesWith,
                IsOneWay = box.OneWay,
                IsFixed = !box.IsTrigger && !CanMove(entity),
            };
        }
        foreach (var (entity, circle, transform) in _world.Query<CircleCollider2D, Transform2D>())
        {
            yield return new Shape(entity, ShapeKind.Circle, transform.Position + circle.Offset)
            {
                Half = new Vector2(circle.Radius),
                Layer = circle.Layer,
                CollidesWith = circle.CollidesWith,
                IsFixed = !circle.IsTrigger && !CanMove(entity),
            };
        }
        if (_controllers is null)
            yield break;
        foreach (
            var (entity, controller, transform) in _world.Query<
                CharacterController2D,
                Transform2D
            >()
        )
        {
            var center = transform.Position + controller.Offset;
            yield return new Shape(entity, ShapeKind.Controller, center)
            {
                Half = controller.HalfSize,
                Layer = controller.Layer,
                CollidesWith = controller.CollidesWith,
            };
        }
    }

    private bool CanMove(Entity entity) =>
        _world.TryGetComponent<RigidBody2D>(entity, out var body) && body.Type != BodyType.Static;

    private string? GetReason(Shape a, Shape b)
    {
        // Level geometry overlapping itself is normal and nobody is waiting for it to collide.
        if (a.IsFixed && b.IsFixed)
            return null;

        var hasController = a.Kind is ShapeKind.Controller || b.Kind is ShapeKind.Controller;
        if (!hasController && _physics is null)
            return null;
        if (hasController && a.Kind == b.Kind)
            return "character controllers don't collide with each other";
        if (hasController && (a.Kind is ShapeKind.Circle || b.Kind is ShapeKind.Circle))
            return "character controllers ignore circle colliders";
        if (!Accepts(a, b) || !Accepts(b, a))
            return "the Layer of one is not in the CollidesWith of the other";
        if (hasController && (a.IsOneWay || b.IsOneWay))
            return "a one-way platform is letting the character controller through";
        return "no reason found; one of them moved, or was added, after the last physics update";

        static bool Accepts(Shape shape, Shape other) =>
            (shape.CollidesWith & (1u << other.Layer)) != 0;
    }

    private static bool Overlap(Shape a, Shape b)
    {
        var distance = Vector2.Abs(b.Center - a.Center);
        if (a.Kind is not ShapeKind.Circle && b.Kind is not ShapeKind.Circle)
        {
            var reach = a.Half + b.Half;
            return reach.X - distance.X > MinOverlap && reach.Y - distance.Y > MinOverlap;
        }

        // From the circle's centre to the nearest point of the other shape.
        var (circle, other) = a.Kind is ShapeKind.Circle ? (a, b) : (b, a);
        var gap =
            other.Kind is ShapeKind.Circle
                ? distance.Length() - other.Half.X
                : Vector2.Max(distance - other.Half, Vector2.Zero).Length();
        return circle.Half.X - gap > MinOverlap;
    }

    private static (Entity, Entity) Normalize(Entity a, Entity b) => a.Id <= b.Id ? (a, b) : (b, a);

    private enum ShapeKind
    {
        Box,
        Circle,
        Controller,
    }

    private readonly record struct Shape(Entity Entity, ShapeKind Kind, Vector2 Center)
    {
        public Vector2 Half { get; init; }
        public int Layer { get; init; }
        public uint CollidesWith { get; init; }
        public bool IsOneWay { get; init; }
        public bool IsFixed { get; init; }
    }
}
