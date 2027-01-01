using System.Numerics;
using Yaeger.Graphics;
using Yaeger.Physics.Components;

namespace Yaeger.ECS;

/// <summary>
/// Looks through a <see cref="World"/> for states that commonly explain "it isn't drawn" or "it
/// vanished", so whoever reads a debug dump has somewhere to start.
/// </summary>
internal static class WorldInspection
{
    private const int MaxListedEntities = 20;

    /// <summary>Describes likely mistakes, one line per kind; empty when none are found.</summary>
    internal static IReadOnlyList<string> FindProblems(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        var problems = new List<string>();

        foreach (var store in world.Stores)
        {
            var ghosts = Enumerable
                .Range(0, store.Count)
                .Select(store.EntityAt)
                .Where(entity => !world.IsAlive(entity));
            Report(
                $"{store.ComponentType.Name} was added after the entity was destroyed, so it still "
                    + "takes effect but is not in world.json",
                ghosts
            );
        }

        Report(
            "Transform2D is not finite",
            Where<Transform2D>(t =>
                !IsFinite(t.Position) || !float.IsFinite(t.Rotation) || !IsFinite(t.Scale)
            )
        );
        Report(
            "Transform3D is not finite",
            Where<Transform3D>(t =>
                !IsFinite(t.Position)
                || !IsFinite(t.Scale)
                || !float.IsFinite(t.Rotation.LengthSquared())
            )
        );
        Report("Velocity2D is not finite", Where<Velocity2D>(v => !IsFinite(v.Linear)));

        Report(
            "drawn with a zero Transform2D scale, so invisible",
            GetDrawn2D(world)
                .Where(e => world.GetComponent<Transform2D>(e) is { Scale: { X: 0f } or { Y: 0f } })
        );
        Report(
            "drawn with a zero Transform3D scale, so invisible",
            GetDrawn3D(world).Where(e => world.GetComponent<Transform3D>(e).Scale == Vector3.Zero)
        );

        Report("Sprite without a Transform2D is never drawn", Without<Sprite, Transform2D>());
        Report("Tilemap without a Transform2D is never drawn", Without<Tilemap, Transform2D>());
        Report(
            "SpriteSheet without a Transform2D is never drawn",
            Without<SpriteSheet, Transform2D>()
        );
        Report(
            "SpriteSheet without an AnimationState is never drawn",
            Without<SpriteSheet, AnimationState>()
        );
        Report(
            "MeshHandle without a Transform3D is never drawn",
            Without<MeshHandle, Transform3D>()
        );
        Report("MeshHandle without a Material3D is never drawn", Without<MeshHandle, Material3D>());

        Report(
            "collider without a Transform2D never collides",
            Without<BoxCollider2D, Transform2D>()
                .Concat(Without<CircleCollider2D, Transform2D>())
                .Concat(Without<CharacterController2D, Transform2D>())
                .Distinct()
        );
        Report(
            "dynamic RigidBody2D without a Velocity2D does not fall or move by itself",
            Where<RigidBody2D>(body => body.Type == BodyType.Dynamic)
                .Where(entity => !Has<Velocity2D>(entity))
        );
        Report(
            "Layer and CollidesWith rule out every collider in the world, so it passes through "
                + "everything",
            GetUncollidable(world)
        );

        Report(
            "CameraFollow targets an entity without a Transform2D (or a destroyed one), so the "
                + "camera is not following",
            Where<CameraFollow>(follow => !Has<Transform2D>(follow.TargetEntity))
        );
        Report(
            "Camera2D zoom is not positive and is treated as 1",
            Where<Camera2D>(camera => !(camera.Zoom > 0f))
        );
        if (world.GetStore<Camera2D>().Count > 1)
            Report("several Camera2D entities; only the first is used", Where<Camera2D>(_ => true));
        if (world.GetStore<Camera3D>().Count > 1)
            Report("several Camera3D entities; only the first is used", Where<Camera3D>(_ => true));
        if (world.GetStore<Camera3D>().Count == 0)
            Report("drawn in 3D, but there is no Camera3D", GetDrawn3D(world));

        return problems;

        void Report(string problem, IEnumerable<Entity> entities)
        {
            var affected = entities.ToList();
            if (affected.Count > 0)
                problems.Add($"{problem}: {ListEntities(world, affected)}");
        }

        IEnumerable<Entity> Where<T>(Func<T, bool> matches)
            where T : struct =>
            world.GetStore<T>().All().Where(pair => matches(pair.Value)).Select(pair => pair.Key);

        IEnumerable<Entity> Without<T, TRequired>()
            where T : struct
            where TRequired : struct =>
            Where<T>(_ => true).Where(entity => !Has<TRequired>(entity));

        bool Has<T>(Entity entity)
            where T : struct => world.GetStore<T>().Contains(entity);
    }

    /// <summary>
    /// Says how many drawn entities the active cameras can see and names the ones they can't. Being
    /// out of view is usually normal, which is why this is separate from <see cref="FindProblems"/>.
    /// </summary>
    internal static IReadOnlyList<string> DescribeView(World world, float aspectRatio)
    {
        ArgumentNullException.ThrowIfNull(world);

        var lines = new List<string>();

        var drawn2D = GetDrawn2D(world).ToList();
        if (drawn2D.Count > 0)
        {
            // Without a camera the 2D renderers draw straight in normalised device coordinates.
            var viewProjection = Matrix4x4.Identity;
            foreach (var (_, camera) in world.GetStore<Camera2D>())
            {
                viewProjection = camera.ViewProjection(aspectRatio);
                break;
            }
            var outside = drawn2D.Where(e => !IsInView(world, e, viewProjection)).ToList();
            lines.Add(DescribeVisibility("2D", drawn2D.Count, outside));
        }

        foreach (var (_, camera) in world.GetStore<Camera3D>())
        {
            var frustum = CameraFrustum.FromMatrix(camera.ViewProjection(aspectRatio));
            var bounded = GetDrawn3D(world).Where(world.GetStore<Aabb3D>().Contains).ToList();
            var outside = bounded
                .Where(e =>
                    !frustum.Intersects(
                        world.GetComponent<Aabb3D>(e),
                        world.GetComponent<Transform3D>(e).ModelMatrix
                    )
                )
                .ToList();
            if (bounded.Count > 0)
                lines.Add(DescribeVisibility("3D (with Aabb3D bounds)", bounded.Count, outside));
            break;
        }

        return lines;

        string DescribeVisibility(string kind, int total, List<Entity> outside) =>
            $"{kind}: {total - outside.Count} of {total} drawn entities are in view"
            + (outside.Count > 0 ? $"; outside: {ListEntities(world, outside)}" : "");
    }

    private static bool IsInView(World world, Entity entity, Matrix4x4 viewProjection)
    {
        // Sprites are unit quads centred on the transform; a tilemap grows from its bottom-left.
        var min = new Vector2(-0.5f);
        var max = new Vector2(0.5f);
        if (world.TryGetComponent<Tilemap>(entity, out var map))
        {
            min = Vector2.Zero;
            max = new Vector2(map.Width, map.Height) * map.TileSize;
        }

        var matrix = world.GetComponent<Transform2D>(entity).TransformMatrix * viewProjection;
        ReadOnlySpan<Vector2> corners = [min, new(max.X, min.Y), new(min.X, max.Y), max];
        var viewMin = new Vector2(float.PositiveInfinity);
        var viewMax = new Vector2(float.NegativeInfinity);
        foreach (var corner in corners)
        {
            var projected = Vector2.Transform(corner, matrix);
            viewMin = Vector2.Min(viewMin, projected);
            viewMax = Vector2.Max(viewMax, projected);
        }

        return viewMin.X <= 1f && viewMin.Y <= 1f && viewMax.X >= -1f && viewMax.Y >= -1f;
    }

    // Mirrors what UnifiedRenderSystem submits, apart from text.
    private static IEnumerable<Entity> GetDrawn2D(World world) =>
        world
            .Query<Sprite, Transform2D>()
            .Select(match => match.Item1)
            .Concat(
                world.Query<SpriteSheet, AnimationState, Transform2D>().Select(match => match.Item1)
            )
            .Concat(world.Query<Tilemap, Transform2D>().Select(match => match.Item1))
            .Distinct();

    // Mirrors what MeshRenderSystem submits.
    private static IEnumerable<Entity> GetDrawn3D(World world) =>
        world.Query<MeshHandle, Transform3D, Material3D>().Select(match => match.Item1);

    // Moving things only: level geometry that matches nothing is not waiting for a collision.
    private static IEnumerable<Entity> GetUncollidable(World world)
    {
        var boxes = world
            .Query<BoxCollider2D, Transform2D>()
            .Select(match => (Entity: match.Item1, match.Item2.Layer, match.Item2.CollidesWith))
            .ToList();
        var all = world
            .Query<CircleCollider2D, Transform2D>()
            .Select(match => (Entity: match.Item1, match.Item2.Layer, match.Item2.CollidesWith))
            .Concat(boxes)
            .ToList();

        var bodies = all.Where(collider =>
            world.TryGetComponent<RigidBody2D>(collider.Entity, out var body)
            && body.Type != BodyType.Static
        );
        // Character controllers only ever collide with boxes.
        var controllers = world
            .Query<CharacterController2D, Transform2D>()
            .Select(match => (Entity: match.Item1, match.Item2.Layer, match.Item2.CollidesWith));
        return bodies
            .Where(mover => IsExcludedByAll(mover, all))
            .Concat(controllers.Where(mover => IsExcludedByAll(mover, boxes)))
            .Select(mover => mover.Entity)
            .Distinct();

        static bool IsExcludedByAll(
            (Entity Entity, int Layer, uint CollidesWith) mover,
            List<(Entity Entity, int Layer, uint CollidesWith)> colliders
        )
        {
            var hasOther = false;
            foreach (var other in colliders)
            {
                if (other.Entity == mover.Entity)
                    continue;
                if (
                    (mover.CollidesWith & (1u << other.Layer)) != 0
                    && (other.CollidesWith & (1u << mover.Layer)) != 0
                )
                    return false;
                hasOther = true;
            }
            return hasOther;
        }
    }

    private static string ListEntities(World world, List<Entity> entities)
    {
        var listed = entities
            .OrderBy(entity => entity.Id)
            .Take(MaxListedEntities)
            .Select(entity =>
                world.TryGetTag(entity, out var tag) ? $"#{entity.Id} \"{tag}\"" : $"#{entity.Id}"
            );
        var remaining = entities.Count - MaxListedEntities;
        return string.Join(", ", listed) + (remaining > 0 ? $" and {remaining} more" : "");
    }

    private static bool IsFinite(Vector2 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y);

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
