using System.Numerics;
using System.Text.Json.Nodes;
using Yaeger.ECS;
using Yaeger.Graphics;
using Yaeger.Physics;
using Yaeger.Physics.Components;
using Yaeger.Physics.Systems;

namespace Yaeger.Tests.Physics;

public class PhysicsInspectionTests
{
    private static Entity CreateBox(
        World world,
        string tag,
        Vector2 position,
        BoxCollider2D collider,
        RigidBody2D? body = null,
        Vector2 velocity = default
    )
    {
        var entity = world.CreateEntity(tag);
        world.AddComponent(entity, new Transform2D(position));
        world.AddComponent(entity, collider);
        if (body is { } rigidBody)
        {
            world.AddComponent(entity, rigidBody);
            world.AddComponent(entity, new Velocity2D(velocity));
        }
        return entity;
    }

    private static Entity CreateController(
        World world,
        Vector2 position,
        uint collidesWith = BoxCollider2D.AllLayers,
        Vector2 velocity = default
    )
    {
        var entity = world.CreateEntity("player");
        world.AddComponent(entity, new Transform2D(position));
        world.AddComponent(entity, new Velocity2D(velocity));
        world.AddComponent(
            entity,
            new CharacterController2D(Vector2.One, collidesWith: collidesWith)
        );
        return entity;
    }

    private static JsonArray ReadSection(PhysicsInspection inspection, string name) =>
        JsonNode.Parse(inspection.Serialize())![name]!.AsArray();

    private static string GetOnlyReason(PhysicsInspection inspection) =>
        Assert.Single(ReadSection(inspection, "overlapsWithoutContact"))![
            "reason"
        ]!.GetValue<string>();

    public static TheoryData<string, BoxCollider2D, bool, float> ContactOutcomes =>
        new()
        {
            { "Resolved", new BoxCollider2D(4, 1), true, 0f },
            { "Trigger", new BoxCollider2D(4, 1, isTrigger: true), true, 0f },
            // Still rising through the platform.
            { "PassedOneWay", new BoxCollider2D(4, 1, oneWay: true), true, 5f },
            { "NoDynamicBody", new BoxCollider2D(4, 1), false, 0f },
        };

    [Theory]
    [MemberData(nameof(ContactOutcomes))]
    public void Serialize_ShouldSayWhatHappenedToContact(
        string expected,
        BoxCollider2D floor,
        bool isDynamic,
        float upwardVelocity
    )
    {
        var world = new World();
        CreateBox(world, "floor", Vector2.Zero, floor);
        CreateBox(
            world,
            "crate",
            new Vector2(0, 0.9f),
            new BoxCollider2D(1, 1),
            isDynamic ? RigidBody2D.CreateDynamic(1) : RigidBody2D.CreateStatic(),
            new Vector2(0, upwardVelocity)
        );
        var physics = new PhysicsWorld2D(world);
        physics.Update(0f);

        var contact = Assert.Single(
            ReadSection(new PhysicsInspection(world, physics, null), "contacts")
        );

        Assert.Equal(expected, contact!["outcome"]!.GetValue<string>());
        Assert.Equal("floor", contact["a"]!["tag"]!.GetValue<string>());
        Assert.Equal("crate", contact["b"]!["tag"]!.GetValue<string>());
    }

    [Fact]
    public void Serialize_ShouldExplainOverlapExcludedByLayers()
    {
        var world = new World();
        CreateBox(world, "floor", Vector2.Zero, new BoxCollider2D(4, 1, layer: 2));
        CreateBox(
            world,
            "crate",
            new Vector2(0, 0.5f),
            new BoxCollider2D(1, 1, collidesWith: 1),
            RigidBody2D.CreateDynamic(1)
        );
        var physics = new PhysicsWorld2D(world);
        physics.Update(0f);

        var inspection = new PhysicsInspection(world, physics, null);

        Assert.Empty(ReadSection(inspection, "contacts"));
        Assert.Contains("CollidesWith", GetOnlyReason(inspection));
    }

    [Fact]
    public void Serialize_ShouldExplainOverlapWithCircleIgnoredByController()
    {
        var world = new World();
        var ball = world.CreateEntity("ball");
        world.AddComponent(ball, new Transform2D(Vector2.Zero));
        world.AddComponent(ball, new CircleCollider2D(1));
        CreateController(world, new Vector2(0.5f, 0));
        var controllers = new CharacterControllerSystem(world, Vector2.Zero);
        controllers.Update(0f);

        var inspection = new PhysicsInspection(world, null, controllers);

        Assert.Equal("character controllers ignore circle colliders", GetOnlyReason(inspection));
    }

    [Fact]
    public void Serialize_ShouldExplainControllerPassingOneWayPlatform()
    {
        var world = new World();
        CreateBox(world, "ledge", Vector2.Zero, new BoxCollider2D(4, 1, oneWay: true));
        CreateController(world, new Vector2(0, -0.5f), velocity: new Vector2(0, 5));
        var controllers = new CharacterControllerSystem(world, Vector2.Zero);
        controllers.Update(0f);

        var inspection = new PhysicsInspection(world, null, controllers);

        Assert.Contains("one-way platform", GetOnlyReason(inspection));
    }

    [Fact]
    public void Serialize_ShouldReportOverlapCreatedAfterLastUpdate()
    {
        var world = new World();
        CreateBox(world, "floor", Vector2.Zero, new BoxCollider2D(4, 1));
        var crate = CreateBox(
            world,
            "crate",
            new Vector2(0, 5),
            new BoxCollider2D(1, 1),
            RigidBody2D.CreateDynamic(1)
        );
        var physics = new PhysicsWorld2D(world);
        physics.Update(0f);
        world.AddComponent(crate, new Transform2D(Vector2.Zero));

        var inspection = new PhysicsInspection(world, physics, null);

        Assert.Contains("after the last physics update", GetOnlyReason(inspection));
    }

    [Fact]
    public void Serialize_ShouldNotReportOverlappingStaticGeometry()
    {
        var world = new World();
        CreateBox(world, "left", Vector2.Zero, new BoxCollider2D(4, 1, layer: 1, collidesWith: 1));
        CreateBox(world, "right", Vector2.One / 2, new BoxCollider2D(4, 1));

        var inspection = new PhysicsInspection(world, new PhysicsWorld2D(world), null);

        Assert.Empty(ReadSection(inspection, "overlapsWithoutContact"));
    }

    [Fact]
    public void Serialize_ShouldNotReportCircleNearBoxCorner()
    {
        // Their bounding boxes overlap, the shapes don't.
        var world = new World();
        CreateBox(world, "box", Vector2.Zero, new BoxCollider2D(2, 2, layer: 1, collidesWith: 2));
        var ball = world.CreateEntity("ball");
        world.AddComponent(ball, new Transform2D(new Vector2(1.9f, 1.9f)));
        world.AddComponent(ball, new CircleCollider2D(1));
        world.AddComponent(ball, RigidBody2D.CreateDynamic(1));

        var inspection = new PhysicsInspection(world, new PhysicsWorld2D(world), null);

        Assert.Empty(ReadSection(inspection, "overlapsWithoutContact"));
    }

    [Fact]
    public void Serialize_ShouldListControllerContactsAndTriggers()
    {
        var world = new World();
        CreateBox(world, "floor", Vector2.Zero, new BoxCollider2D(4, 1));
        CreateBox(world, "coin", new Vector2(0, 1), new BoxCollider2D(1, 1, isTrigger: true));
        CreateController(world, new Vector2(0, 1));
        var controllers = new CharacterControllerSystem(world);
        controllers.Update(1f / 60f);

        var inspection = new PhysicsInspection(world, new PhysicsWorld2D(world), controllers);

        var contact = Assert.Single(ReadSection(inspection, "controllerContacts"));
        Assert.Equal("floor", contact!["other"]!["tag"]!.GetValue<string>());
        var trigger = Assert.Single(ReadSection(inspection, "controllerTriggers"));
        Assert.Equal("coin", trigger!["trigger"]!["tag"]!.GetValue<string>());
        Assert.Empty(ReadSection(inspection, "overlapsWithoutContact"));
    }

    [Fact]
    public void Summarize_ShouldCountContactsByOutcome()
    {
        var world = new World();
        CreateBox(world, "floor", Vector2.Zero, new BoxCollider2D(4, 1));
        CreateBox(
            world,
            "crate",
            new Vector2(0, 0.9f),
            new BoxCollider2D(1, 1),
            RigidBody2D.CreateDynamic(1)
        );
        var physics = new PhysicsWorld2D(world);
        physics.Update(0f);

        var lines = new PhysicsInspection(world, physics, null).Summarize();

        Assert.Equal("1 contacts in the last step: 1 Resolved", Assert.Single(lines));
    }
}
