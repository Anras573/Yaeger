using System.Numerics;
using Yaeger.ECS;
using Yaeger.Graphics;
using Yaeger.Physics.Components;

namespace Yaeger.Tests.ECS;

public class WorldInspectionTests
{
    private static readonly Transform2D Origin = new(Vector2.Zero);

    private static Entity CreateSprite(World world, Transform2D transform, string tag)
    {
        var entity = world.CreateEntity(tag);
        world.AddComponent(entity, new Sprite("a.png"));
        world.AddComponent(entity, transform);
        return entity;
    }

    [Fact]
    public void FindProblems_ShouldBeEmpty_ForHealthyWorld()
    {
        var world = new World();
        var target = CreateSprite(world, Origin, "hero");
        var camera = world.CreateEntity();
        world.AddComponent(camera, new Camera2D(Vector2.Zero));
        world.AddComponent(camera, new CameraFollow(target));

        Assert.Empty(WorldInspection.FindProblems(world));
    }

    [Fact]
    public void FindProblems_ShouldReportNonFiniteTransform()
    {
        var world = new World();
        CreateSprite(world, new Transform2D(new Vector2(float.NaN, 0)), "hero");

        var problem = Assert.Single(WorldInspection.FindProblems(world));

        Assert.Equal("Transform2D is not finite: #1 \"hero\"", problem);
    }

    [Fact]
    public void FindProblems_ShouldReportZeroScale()
    {
        var world = new World();
        CreateSprite(world, new Transform2D(Vector2.Zero, 0f, new Vector2(1, 0)), "hero");

        var problem = Assert.Single(WorldInspection.FindProblems(world));

        Assert.StartsWith("drawn with a zero Transform2D scale", problem);
    }

    [Fact]
    public void FindProblems_ShouldReportSpriteWithoutTransform()
    {
        var world = new World();
        world.AddComponent(world.CreateEntity(), new Sprite("a.png"));

        var problem = Assert.Single(WorldInspection.FindProblems(world));

        Assert.Equal("Sprite without a Transform2D is never drawn: #1", problem);
    }

    [Fact]
    public void FindProblems_ShouldReportComponentOnDestroyedEntity()
    {
        var world = new World();
        var entity = world.CreateEntity();
        world.DestroyEntity(entity);
        world.AddComponent(entity, Origin);

        var problem = Assert.Single(WorldInspection.FindProblems(world));

        Assert.StartsWith("Transform2D was added after the entity was destroyed", problem);
    }

    [Fact]
    public void FindProblems_ShouldReportCameraFollowingDestroyedTarget()
    {
        var world = new World();
        var target = CreateSprite(world, Origin, "hero");
        var camera = world.CreateEntity();
        world.AddComponent(camera, new Camera2D(Vector2.Zero));
        world.AddComponent(camera, new CameraFollow(target));
        world.DestroyEntity(target);

        var problem = Assert.Single(WorldInspection.FindProblems(world));

        Assert.StartsWith("CameraFollow targets", problem);
    }

    [Fact]
    public void FindProblems_ShouldReportMeshesWithoutCamera()
    {
        var world = new World();
        var mesh = world.CreateEntity();
        world.AddComponent(mesh, new MeshHandle(1));
        world.AddComponent(mesh, Transform3D.Identity);
        world.AddComponent(mesh, new Material3D());

        var problem = Assert.Single(WorldInspection.FindProblems(world));

        Assert.Equal("drawn in 3D, but there is no Camera3D: #1", problem);
    }

    [Fact]
    public void FindProblems_ShouldShortenLongEntityLists()
    {
        var world = new World();
        for (var i = 0; i < 25; i++)
            world.AddComponent(world.CreateEntity(), new Sprite("a.png"));

        var problem = Assert.Single(WorldInspection.FindProblems(world));

        Assert.EndsWith("#20 and 5 more", problem);
    }

    [Fact]
    public void DescribeView_ShouldNameSpritesOutsideTheCamera()
    {
        var world = new World();
        world.AddComponent(world.CreateEntity(), new Camera2D(new Vector2(100, 0)));
        // The visible span is x 98..102 and y -1..1, so a unit sprite at 102.4 still overlaps it.
        CreateSprite(world, new Transform2D(new Vector2(102.4f, 0)), "edge");
        CreateSprite(world, new Transform2D(new Vector2(102.6f, 0)), "outside");

        var line = Assert.Single(WorldInspection.DescribeView(world, aspectRatio: 2f));

        Assert.Equal("2D: 1 of 2 drawn entities are in view; outside: #3 \"outside\"", line);
    }

    [Fact]
    public void DescribeView_ShouldMeasureTilemapFromItsBottomLeftCorner()
    {
        var world = new World();
        world.AddComponent(world.CreateEntity(), new Camera2D(new Vector2(9, 1)));
        var map = world.CreateEntity("level");
        world.AddComponent(map, new Tilemap(new Tileset("t.png", 1, 1), 10, 2, Vector2.One));
        world.AddComponent(map, Origin);

        var line = Assert.Single(WorldInspection.DescribeView(world, aspectRatio: 1f));

        Assert.Equal("2D: 1 of 1 drawn entities are in view", line);
    }

    [Fact]
    public void DescribeView_ShouldNameMeshesBehindTheCamera()
    {
        var world = new World();
        world.AddComponent(
            world.CreateEntity(),
            Camera3D.Default with
            {
                Position = Vector3.Zero,
                Target = -Vector3.UnitZ,
            }
        );
        foreach (var z in new[] { -5f, 5f })
        {
            var mesh = world.CreateEntity();
            world.AddComponent(mesh, new MeshHandle(1));
            world.AddComponent(mesh, Transform3D.Identity with { Position = new Vector3(0, 0, z) });
            world.AddComponent(mesh, new Material3D());
            world.AddComponent(mesh, new Aabb3D(new Vector3(-0.5f), new Vector3(0.5f)));
        }

        var line = Assert.Single(WorldInspection.DescribeView(world, aspectRatio: 1f));

        Assert.EndsWith("1 of 2 drawn entities are in view; outside: #3", line);
    }

    [Fact]
    public void FindProblems_ShouldReportColliderWithoutTransform()
    {
        var world = new World();
        world.AddComponent(world.CreateEntity("wall"), new BoxCollider2D(1, 1));

        var problem = Assert.Single(WorldInspection.FindProblems(world));

        Assert.Equal("collider without a Transform2D never collides: #1 \"wall\"", problem);
    }

    [Fact]
    public void FindProblems_ShouldReportDynamicBodyWithoutVelocity()
    {
        var world = new World();
        world.AddComponent(world.CreateEntity("crate"), RigidBody2D.CreateDynamic(1));
        world.AddComponent(world.CreateEntity("wall"), RigidBody2D.CreateStatic());

        var problem = Assert.Single(WorldInspection.FindProblems(world));

        Assert.EndsWith("does not fall or move by itself: #1 \"crate\"", problem);
    }

    [Theory]
    [InlineData(0u, true)]
    [InlineData(1u << 3, false)]
    public void FindProblems_ShouldReportControllerThatCanHitNothing(uint mask, bool isReported)
    {
        var world = new World();
        var floor = world.CreateEntity("floor");
        world.AddComponent(floor, Origin);
        world.AddComponent(floor, new BoxCollider2D(4, 1, layer: 3));
        var player = world.CreateEntity("player");
        world.AddComponent(player, new Transform2D(new Vector2(0, -50)));
        world.AddComponent(player, new CharacterController2D(Vector2.One, collidesWith: mask));

        var problems = WorldInspection.FindProblems(world);

        Assert.Equal(
            isReported,
            problems.Any(problem => problem.EndsWith("everything: #2 \"player\""))
        );
    }

    [Fact]
    public void FindProblems_ShouldReportOnlyMovingBodyExcludedByLayers()
    {
        var world = new World();
        var floor = world.CreateEntity("floor");
        world.AddComponent(floor, Origin);
        world.AddComponent(floor, new BoxCollider2D(4, 1, collidesWith: 1 << 1));
        var crate = world.CreateEntity("crate");
        world.AddComponent(crate, Origin);
        world.AddComponent(crate, new BoxCollider2D(1, 1, layer: 2));
        world.AddComponent(crate, Velocity2D.Zero);
        world.AddComponent(crate, RigidBody2D.CreateDynamic(1));

        var problem = Assert.Single(WorldInspection.FindProblems(world));

        Assert.EndsWith("everything: #2 \"crate\"", problem);
    }
}
