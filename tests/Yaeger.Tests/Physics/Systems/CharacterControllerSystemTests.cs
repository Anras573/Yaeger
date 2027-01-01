using System.Numerics;
using Yaeger.ECS;
using Yaeger.Graphics;
using Yaeger.Physics.Components;
using Yaeger.Physics.Systems;

namespace Yaeger.Tests.Physics.Systems;

public class CharacterControllerSystemTests
{
    // ── Grounding ─────────────────────────────────────────────────────────────

    [Fact]
    public void Update_FallingOntoFloor_ShouldLandWithZeroBounceAndBeGrounded()
    {
        // Arrange — a wide floor; the controller starts well above it and falls.
        var world = new World();

        var floor = world.CreateEntity();
        world.AddComponent(floor, new Transform2D(new Vector2(0, 0)));
        world.AddComponent(floor, new BoxCollider2D(10, 1));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(0, 5)));
        world.AddComponent(player, Velocity2D.Zero);
        world.AddComponent(player, new CharacterController2D(1, 1));

        var system = new CharacterControllerSystem(world, new Vector2(0, -20));

        // Act — simulate long enough to fall and settle.
        for (var i = 0; i < 180; i++)
            system.Update(1f / 60f);

        // Assert — resting exactly on top (floor top 0.5 + half-height 0.5), zero velocity, grounded.
        var position = world.GetComponent<Transform2D>(player).Position;
        var velocity = world.GetComponent<Velocity2D>(player);
        var controller = world.GetComponent<CharacterController2D>(player);

        Assert.Equal(1.0f, position.Y, 0.01f);
        Assert.Equal(0f, velocity.Linear.Y);
        Assert.True(controller.IsGrounded);
        Assert.Equal(Vector2.UnitY, controller.GroundNormal);
    }

    [Fact]
    public void Update_RestingOnFloor_ShouldStayGroundedEveryStep()
    {
        var world = new World();

        var floor = world.CreateEntity();
        world.AddComponent(floor, new Transform2D(new Vector2(0, 0)));
        world.AddComponent(floor, new BoxCollider2D(10, 1));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(0, 1.0f)));
        world.AddComponent(player, Velocity2D.Zero);
        world.AddComponent(player, new CharacterController2D(1, 1));

        var system = new CharacterControllerSystem(world, new Vector2(0, -20));

        for (var i = 0; i < 10; i++)
        {
            system.Update(1f / 60f);
            Assert.True(world.GetComponent<CharacterController2D>(player).IsGrounded);
        }
    }

    [Fact]
    public void Update_NoFloorBelow_ShouldNotBeGrounded()
    {
        var world = new World();

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(0, 5)));
        world.AddComponent(player, Velocity2D.Zero);
        world.AddComponent(player, new CharacterController2D(1, 1));

        var system = new CharacterControllerSystem(world, new Vector2(0, -20));

        system.Update(1f / 60f);

        Assert.False(world.GetComponent<CharacterController2D>(player).IsGrounded);
    }

    // ── Sliding ───────────────────────────────────────────────────────────────

    [Fact]
    public void Update_RunningIntoWall_ShouldStopHorizontalButPreserveVertical()
    {
        // Arrange — a tall wall to the right; the controller moves right and falls simultaneously.
        var world = new World();

        var wall = world.CreateEntity();
        world.AddComponent(wall, new Transform2D(new Vector2(5, 0)));
        world.AddComponent(wall, new BoxCollider2D(1, 10));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(4.0f, 0)));
        world.AddComponent(player, new Velocity2D(5, -3));
        world.AddComponent(player, new CharacterController2D(1, 1));

        var system = new CharacterControllerSystem(world, new Vector2(0, -20));

        // Act
        system.Update(0.01f);

        // Assert — horizontal motion stopped dead by the wall...
        var velocity = world.GetComponent<Velocity2D>(player);
        var position = world.GetComponent<Transform2D>(player).Position;
        var controller = world.GetComponent<CharacterController2D>(player);

        Assert.Equal(0f, velocity.Linear.X);
        Assert.Equal(4.0f, position.X, 0.0001f); // pushed back to touching, not past it
        Assert.True(controller.IsTouchingWallRight);
        Assert.False(controller.IsTouchingWallLeft);

        // ...but vertical (falling) motion is untouched by the wall (still falling, not zeroed).
        Assert.True(velocity.Linear.Y < 0f);
    }

    [Fact]
    public void Update_WallToTheLeft_ShouldSetIsTouchingWallLeft()
    {
        var world = new World();

        var wall = world.CreateEntity();
        world.AddComponent(wall, new Transform2D(new Vector2(-5, 0)));
        world.AddComponent(wall, new BoxCollider2D(1, 10));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(-4.0f, 0)));
        world.AddComponent(player, new Velocity2D(-5, 0));
        world.AddComponent(player, new CharacterController2D(1, 1));

        var system = new CharacterControllerSystem(world, Vector2.Zero);

        system.Update(0.01f);

        var controller = world.GetComponent<CharacterController2D>(player);
        Assert.True(controller.IsTouchingWallLeft);
        Assert.False(controller.IsTouchingWallRight);
        Assert.Equal(0f, world.GetComponent<Velocity2D>(player).Linear.X);
    }

    // ── Ceiling ───────────────────────────────────────────────────────────────

    [Fact]
    public void Update_HittingCeiling_ShouldZeroUpwardVelocityAndSetFlag()
    {
        var world = new World();

        var ceiling = world.CreateEntity();
        world.AddComponent(ceiling, new Transform2D(new Vector2(0, 5)));
        world.AddComponent(ceiling, new BoxCollider2D(10, 1));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(0, 4.0f)));
        world.AddComponent(player, new Velocity2D(0, 8));
        world.AddComponent(player, new CharacterController2D(1, 1));

        var system = new CharacterControllerSystem(world, Vector2.Zero);

        system.Update(0.01f);

        var controller = world.GetComponent<CharacterController2D>(player);
        Assert.True(controller.IsTouchingCeiling);
        Assert.False(controller.IsGrounded);
        Assert.Equal(0f, world.GetComponent<Velocity2D>(player).Linear.Y);
    }

    // ── Depenetration ─────────────────────────────────────────────────────────

    [Fact]
    public void Update_SpawnedEmbeddedInFloor_ShouldDepenetrateUpwardNotSideways()
    {
        // Arrange — a wide, thin floor; the controller spawns overlapping it from above (not
        // moving), which must push it straight up, never sideways.
        var world = new World();

        var floor = world.CreateEntity();
        world.AddComponent(floor, new Transform2D(new Vector2(0, 0)));
        world.AddComponent(floor, new BoxCollider2D(10, 1));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(0, 0.3f)));
        world.AddComponent(player, Velocity2D.Zero);
        world.AddComponent(player, new CharacterController2D(1, 1));

        var system = new CharacterControllerSystem(world, Vector2.Zero);

        // Act — dt = 0 isolates depenetration from any velocity integration.
        system.Update(0f);

        // Assert
        var position = world.GetComponent<Transform2D>(player).Position;
        Assert.Equal(0f, position.X, 0.0001f);
        Assert.Equal(1.0f, position.Y, 0.0001f);
        Assert.True(world.GetComponent<CharacterController2D>(player).IsGrounded);
    }

    // ── Seam crossing ─────────────────────────────────────────────────────────

    [Fact]
    public void Update_RunningAcrossSeamBetweenAdjacentColliders_ShouldNeverSnag()
    {
        // Arrange — two adjacent, same-height floor colliders (as if two merged tilemap
        // rectangles meeting at x = 5), and a controller resting on top moving across the seam.
        var world = new World();

        var floorLeft = world.CreateEntity();
        world.AddComponent(floorLeft, new Transform2D(new Vector2(0, 0)));
        world.AddComponent(floorLeft, new BoxCollider2D(10, 1));

        var floorRight = world.CreateEntity();
        world.AddComponent(floorRight, new Transform2D(new Vector2(10, 0)));
        world.AddComponent(floorRight, new BoxCollider2D(10, 1));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(3, 1.0f))); // resting on top
        world.AddComponent(player, new Velocity2D(2, 0));
        world.AddComponent(player, new CharacterController2D(1, 1));

        var system = new CharacterControllerSystem(world, new Vector2(0, -20));

        // Act — run across the seam at x = 5 (and the far collider's own right edge at x = 15).
        for (var i = 0; i < 240; i++) // 4 seconds @ 2 units/s => travels 8 units, well past x=5
        {
            system.Update(1f / 60f);

            var controller = world.GetComponent<CharacterController2D>(player);
            var y = world.GetComponent<Transform2D>(player).Position.Y;

            // Assert — never snags: stays grounded, Y never drops, and no phantom wall contact.
            Assert.True(controller.IsGrounded);
            Assert.Equal(1.0f, y, 0.01f);
            Assert.False(controller.IsTouchingWallLeft);
            Assert.False(controller.IsTouchingWallRight);
        }

        Assert.True(world.GetComponent<Transform2D>(player).Position.X > 5f);
    }

    // ── One-way platforms ─────────────────────────────────────────────────────

    [Fact]
    public void Update_OneWayPlatform_JumpingThroughFromBelow_ShouldPassThrough()
    {
        // Arrange — start close enough below the platform (which spans y [1.75, 2.25]) that,
        // with a small step size, the controller actually overlaps it for several frames while
        // rising — exercising the one-way filter itself, not just tunneling clean over it.
        var world = new World();

        var platform = world.CreateEntity();
        world.AddComponent(platform, new Transform2D(new Vector2(0, 2)));
        world.AddComponent(platform, new BoxCollider2D(new Vector2(10, 0.5f), oneWay: true));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(0, 1.6f)));
        world.AddComponent(player, new Velocity2D(0, 8)); // jumping up through it
        world.AddComponent(player, new CharacterController2D(1, 1));

        var system = new CharacterControllerSystem(world, Vector2.Zero);

        // Act — small steps so the controller genuinely overlaps the platform band en route.
        for (var i = 0; i < 20; i++) // 0.2s @ 8 units/s => travels 1.6 units total
            system.Update(0.01f);

        // Assert — passed cleanly through and above the platform, never treated as ground.
        var position = world.GetComponent<Transform2D>(player).Position;
        Assert.True(position.Y > 2.5f);
        Assert.False(world.GetComponent<CharacterController2D>(player).IsGrounded);
    }

    [Fact]
    public void Update_OneWayPlatform_LandingFromAbove_ShouldRestOnTop()
    {
        var world = new World();

        var platform = world.CreateEntity();
        world.AddComponent(platform, new Transform2D(new Vector2(0, 2)));
        world.AddComponent(platform, new BoxCollider2D(new Vector2(10, 0.5f), oneWay: true));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(0, 5)));
        world.AddComponent(player, Velocity2D.Zero);
        world.AddComponent(player, new CharacterController2D(1, 1));

        var system = new CharacterControllerSystem(world, new Vector2(0, -20));

        for (var i = 0; i < 120; i++)
            system.Update(1f / 60f);

        // Platform top = 2 + 0.25 = 2.25; resting center = 2.25 + 0.5 = 2.75.
        var position = world.GetComponent<Transform2D>(player).Position;
        Assert.Equal(2.75f, position.Y, 0.01f);
        Assert.True(world.GetComponent<CharacterController2D>(player).IsGrounded);
    }

    // ── Step-up ───────────────────────────────────────────────────────────────

    [Fact]
    public void Update_ShortLedgeWithinStepHeight_ShouldClimbInsteadOfStopping()
    {
        // Arrange — a 0.3-unit curb, and a controller with a 0.5 step height running into it.
        var world = new World();

        var floor = world.CreateEntity();
        world.AddComponent(floor, new Transform2D(new Vector2(-2.5f, 0)));
        world.AddComponent(floor, new BoxCollider2D(5, 1)); // top = 0.5, spans x [-5, 0]

        var curb = world.CreateEntity();
        world.AddComponent(curb, new Transform2D(new Vector2(2.5f, 0.3f)));
        world.AddComponent(curb, new BoxCollider2D(5, 1)); // top = 0.8, spans x [0, 5]

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(-0.3f, 1.0f))); // resting on floor
        world.AddComponent(player, new Velocity2D(2, 0));
        world.AddComponent(player, new CharacterController2D(1, 1, stepHeight: 0.5f));

        var system = new CharacterControllerSystem(world, new Vector2(0, -20));

        // Act
        for (var i = 0; i < 60; i++) // 1 second — plenty to cross onto the curb and settle
            system.Update(1f / 60f);

        // Assert — climbed onto the curb (resting at its top, 0.8 + half-height 0.5 = 1.3),
        // not blocked by it.
        var controller = world.GetComponent<CharacterController2D>(player);
        var position = world.GetComponent<Transform2D>(player).Position;
        Assert.True(position.X > 0.3f);
        Assert.Equal(1.3f, position.Y, 0.05f);
        Assert.False(controller.IsTouchingWallRight);
    }

    [Fact]
    public void Update_TallObstacleExceedingStepHeight_ShouldBlockNormally()
    {
        // Arrange — a full-height wall, far taller than the controller's step height.
        var world = new World();

        var floor = world.CreateEntity();
        world.AddComponent(floor, new Transform2D(new Vector2(-2.5f, 0)));
        world.AddComponent(floor, new BoxCollider2D(5, 1));

        var wall = world.CreateEntity();
        world.AddComponent(wall, new Transform2D(new Vector2(1, 5)));
        world.AddComponent(wall, new BoxCollider2D(1, 10)); // spans y [0, 10] — far above step height

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(-0.3f, 1.0f)));
        world.AddComponent(player, new Velocity2D(2, 0));
        world.AddComponent(player, new CharacterController2D(1, 1, stepHeight: 0.5f));

        var system = new CharacterControllerSystem(world, new Vector2(0, -20));

        for (var i = 0; i < 60; i++)
            system.Update(1f / 60f);

        var controller = world.GetComponent<CharacterController2D>(player);
        Assert.True(controller.IsTouchingWallRight);
        Assert.Equal(1.0f, world.GetComponent<Transform2D>(player).Position.Y, 0.01f);
    }

    // ── Layer / mask filtering ────────────────────────────────────────────────

    [Fact]
    public void Update_ObstacleOnNonMatchingLayer_ShouldBeIgnored()
    {
        var world = new World();

        var wall = world.CreateEntity();
        world.AddComponent(wall, new Transform2D(new Vector2(5, 0)));
        world.AddComponent(wall, new BoxCollider2D(1, 10, layer: 1, collidesWith: 1u << 1));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(4.5f, 0)));
        world.AddComponent(player, new Velocity2D(5, 0));
        world.AddComponent(
            player,
            new CharacterController2D(1, 1, layer: 0, collidesWith: 1u << 0)
        );

        var system = new CharacterControllerSystem(world, Vector2.Zero);

        system.Update(0.1f);

        // Assert — the controller's mask doesn't include the wall's layer, so it passes through.
        var controller = world.GetComponent<CharacterController2D>(player);
        Assert.False(controller.IsTouchingWallRight);
        Assert.Equal(5f, world.GetComponent<Velocity2D>(player).Linear.X);
    }

    [Fact]
    public void Update_TriggerCollider_ShouldBeIgnoredForMovement()
    {
        var world = new World();

        var sensor = world.CreateEntity();
        world.AddComponent(sensor, new Transform2D(new Vector2(5, 0)));
        world.AddComponent(sensor, new BoxCollider2D(1, 10, isTrigger: true));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(4.5f, 0)));
        world.AddComponent(player, new Velocity2D(5, 0));
        world.AddComponent(player, new CharacterController2D(1, 1));

        var system = new CharacterControllerSystem(world, Vector2.Zero);

        system.Update(0.1f);

        var controller = world.GetComponent<CharacterController2D>(player);
        Assert.False(controller.IsTouchingWallRight);
        Assert.Equal(5f, world.GetComponent<Velocity2D>(player).Linear.X);
    }

    // ── GravityScale independence ─────────────────────────────────────────────

    [Fact]
    public void Update_GravityScale_ShouldScaleControllerGravityIndependently()
    {
        var world = new World();

        var unscaled = world.CreateEntity();
        world.AddComponent(unscaled, new Transform2D(new Vector2(0, 10)));
        world.AddComponent(unscaled, Velocity2D.Zero);
        world.AddComponent(unscaled, new CharacterController2D(1, 1, gravityScale: 1f));

        var doubled = world.CreateEntity();
        world.AddComponent(doubled, new Transform2D(new Vector2(10, 10)));
        world.AddComponent(doubled, Velocity2D.Zero);
        world.AddComponent(doubled, new CharacterController2D(1, 1, gravityScale: 2f));

        var system = new CharacterControllerSystem(world, new Vector2(0, -10));

        system.Update(1f);

        var unscaledVelocity = world.GetComponent<Velocity2D>(unscaled).Linear.Y;
        var doubledVelocity = world.GetComponent<Velocity2D>(doubled).Linear.Y;

        Assert.Equal(-10f, unscaledVelocity, 0.001f);
        Assert.Equal(-20f, doubledVelocity, 0.001f);
    }

    [Fact]
    public void Constructor_DefaultGravity_ShouldBeEarthLike()
    {
        var world = new World();
        var system = new CharacterControllerSystem(world);

        Assert.Equal(new Vector2(0, -9.81f), system.Gravity);
    }

    // ── Rider carrying (moving platforms) ─────────────────────────────────────

    [Fact]
    public void Update_RestingOnHorizontallyMovingPlatform_ShouldBeCarriedAlong()
    {
        // Arrange — a platform moving right at 2 units/s, and a controller resting on top with
        // no input of its own. Without carrying, the controller would stay put while the
        // platform slides out from under it.
        var world = new World();

        var platform = world.CreateEntity();
        world.AddComponent(platform, new Transform2D(new Vector2(0, 0)));
        world.AddComponent(platform, Velocity2D.Zero); // stationary until contact is established
        world.AddComponent(platform, RigidBody2D.CreateKinematic());
        world.AddComponent(platform, new BoxCollider2D(10, 1));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(0, 1.0f))); // resting on top
        world.AddComponent(player, Velocity2D.Zero);
        world.AddComponent(player, new CharacterController2D(1, 1));

        var movementSystem = new MovementSystem(world);
        var controllerSystem = new CharacterControllerSystem(world, Vector2.Zero); // isolate carry

        // Establish contact first, with the platform still stationary — a controller can't be
        // carried by a platform it hasn't landed on yet.
        controllerSystem.Update(0f);
        Assert.True(world.GetComponent<CharacterController2D>(player).IsGrounded);

        // Act — now start the platform moving and ride it for 1 simulated second (2 units).
        // Move the platform first, then the rider, each step — the documented calling order for
        // carrying to work.
        world.AddComponent(platform, new Velocity2D(2, 0));

        const float dt = 1f / 60f;
        for (var i = 0; i < 60; i++)
        {
            movementSystem.Update(dt);
            controllerSystem.Update(dt);
        }

        // Assert — carried to (approximately) the same x the platform reached, and never lost
        // its footing along the way.
        var platformX = world.GetComponent<Transform2D>(platform).Position.X;
        var playerPosition = world.GetComponent<Transform2D>(player).Position;
        Assert.Equal(2.0f, platformX, 0.01f);
        Assert.Equal(platformX, playerPosition.X, 0.01f);
        Assert.Equal(1.0f, playerPosition.Y, 0.01f);
        Assert.True(world.GetComponent<CharacterController2D>(player).IsGrounded);
    }

    [Fact]
    public void Update_RestingOnDownwardMovingPlatform_ShouldNotFlickerUngrounded()
    {
        // Arrange — a platform descending at 2 units/s under a controller already resting on it,
        // with gravity constantly adding downward velocity every step. Without carrying, the
        // controller would repeatedly fall behind the descending platform (losing contact),
        // then catch back up under gravity, then fall behind again.
        var world = new World();

        var platform = world.CreateEntity();
        world.AddComponent(platform, new Transform2D(new Vector2(0, 10)));
        world.AddComponent(platform, Velocity2D.Zero); // stationary until contact is established
        world.AddComponent(platform, RigidBody2D.CreateKinematic());
        world.AddComponent(platform, new BoxCollider2D(10, 1));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(0, 11.0f))); // resting on top
        world.AddComponent(player, Velocity2D.Zero);
        world.AddComponent(player, new CharacterController2D(1, 1));

        var movementSystem = new MovementSystem(world);
        var controllerSystem = new CharacterControllerSystem(world, new Vector2(0, -10));

        // Establish contact first, with the platform still stationary — a controller can't be
        // carried by a platform it hasn't landed on yet.
        controllerSystem.Update(0f);
        Assert.True(world.GetComponent<CharacterController2D>(player).IsGrounded);

        // Act — now start the platform descending and ride it down for 1 simulated second.
        world.AddComponent(platform, new Velocity2D(0, -2));

        const float dt = 1f / 60f;
        for (var i = 0; i < 60; i++)
        {
            movementSystem.Update(dt);
            controllerSystem.Update(dt);

            // Assert — grounded every single step; never flickers false while riding down.
            Assert.True(
                world.GetComponent<CharacterController2D>(player).IsGrounded,
                $"Flickered ungrounded at step {i}"
            );
        }

        // Assert — descended together with the platform (top of platform + half the
        // controller's height).
        var platformY = world.GetComponent<Transform2D>(platform).Position.Y;
        var playerY = world.GetComponent<Transform2D>(player).Position.Y;
        Assert.Equal(8.0f, platformY, 0.01f);
        Assert.Equal(platformY + 1.0f, playerY, 0.01f);
    }

    [Fact]
    public void Update_RidingPlatformIntoWall_ShouldPinRiderInsteadOfPushingThrough()
    {
        // Arrange — a platform carrying a stationary rider straight into a wall ahead.
        var world = new World();

        var platform = world.CreateEntity();
        world.AddComponent(platform, new Transform2D(new Vector2(0, 0)));
        world.AddComponent(platform, new Velocity2D(2, 0));
        world.AddComponent(platform, RigidBody2D.CreateKinematic());
        world.AddComponent(platform, new BoxCollider2D(10, 1));

        var wall = world.CreateEntity();
        world.AddComponent(wall, new Transform2D(new Vector2(2, 0)));
        world.AddComponent(wall, RigidBody2D.CreateStatic());
        world.AddComponent(wall, new BoxCollider2D(1, 10)); // spans x=[1.5, 2.5], y=[-5, 5]

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(0, 1.0f))); // resting on platform
        world.AddComponent(player, Velocity2D.Zero);
        world.AddComponent(player, new CharacterController2D(1, 1));

        var movementSystem = new MovementSystem(world);
        var controllerSystem = new CharacterControllerSystem(world, Vector2.Zero);

        const float dt = 1f / 60f;

        // Act — 1.5 simulated seconds; unobstructed, the platform (and an unimpeded rider)
        // would travel 3 units, well past the wall.
        for (var i = 0; i < 90; i++)
        {
            movementSystem.Update(dt);
            controllerSystem.Update(dt);
        }

        // Assert — pinned at the wall's near face (1.5 - half-width 0.5 = 1.0), not carried
        // through it, and still resting on the platform underneath.
        var playerPosition = world.GetComponent<Transform2D>(player).Position;
        Assert.Equal(1.0f, playerPosition.X, 0.05f);
        Assert.True(
            playerPosition.X < 1.5f,
            $"Expected to stay clear of the wall, got x={playerPosition.X}"
        );

        var controller = world.GetComponent<CharacterController2D>(player);
        Assert.True(controller.IsTouchingWallRight);
        Assert.True(controller.IsGrounded);
    }

    [Fact]
    public void Update_GroundEntityDestroyed_ShouldStopCarryingWithoutThrowing()
    {
        // Arrange
        var world = new World();

        var platform = world.CreateEntity();
        world.AddComponent(platform, new Transform2D(new Vector2(0, 0)));
        world.AddComponent(platform, new Velocity2D(2, 0));
        world.AddComponent(platform, RigidBody2D.CreateKinematic());
        world.AddComponent(platform, new BoxCollider2D(10, 1));

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(0, 1.0f)));
        world.AddComponent(player, Velocity2D.Zero);
        world.AddComponent(player, new CharacterController2D(1, 1));

        var movementSystem = new MovementSystem(world);
        var controllerSystem = new CharacterControllerSystem(world, new Vector2(0, -10));

        movementSystem.Update(1f / 60f);
        controllerSystem.Update(1f / 60f);
        Assert.NotNull(world.GetComponent<CharacterController2D>(player).GroundEntity);

        // Act — destroy the platform out from under the rider, then step again.
        world.DestroyEntity(platform);
        var exception = Record.Exception(() => controllerSystem.Update(1f / 60f));

        // Assert — no crash, ground entity cleared, and (with gravity now unopposed) falling.
        Assert.Null(exception);
        var controller = world.GetComponent<CharacterController2D>(player);
        Assert.Null(controller.GroundEntity);
        Assert.False(controller.IsGrounded);
    }

    // ── Gravity-relative grounding ────────────────────────────────────────────

    [Theory]
    [InlineData(0f, -20f, 0f, -1f)] // down: floor below
    [InlineData(0f, 20f, 0f, 1f)] // up: ceiling above
    [InlineData(20f, 0f, 1f, 0f)] // right: wall to the right
    [InlineData(-20f, 0f, -1f, 0f)] // left: wall to the left
    public void Update_GravityInCardinalDirection_ShouldGroundAgainstSurfaceInThatDirection(
        float gx,
        float gy,
        float dirX,
        float dirY
    )
    {
        var world = new World();
        var dir = new Vector2(dirX, dirY);

        var surface = world.CreateEntity();
        var surfaceBox = Math.Abs(dirX) > 0 ? new BoxCollider2D(1, 10) : new BoxCollider2D(10, 1);
        world.AddComponent(surface, new Transform2D(dir * 0f));
        world.AddComponent(surface, surfaceBox);

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(-dir * 5f));
        world.AddComponent(player, Velocity2D.Zero);
        world.AddComponent(player, new CharacterController2D(1, 1));

        var system = new CharacterControllerSystem(world, new Vector2(gx, gy));

        for (var i = 0; i < 180; i++)
            system.Update(1f / 60f);

        var controller = world.GetComponent<CharacterController2D>(player);
        Assert.True(controller.IsGrounded);
        Assert.Equal(-dir, controller.GroundNormal);
        Assert.Equal(surface, controller.GroundEntity);
    }

    // ── Trigger & contact events ──────────────────────────────────────────────

    private static (World, Entity, Entity) TriggerSetup(int layer = 0, uint mask = uint.MaxValue)
    {
        var world = new World();
        var trigger = world.CreateEntity();
        world.AddComponent(trigger, new Transform2D(new Vector2(0, 0)));
        world.AddComponent(
            trigger,
            new BoxCollider2D(2, 2)
            {
                IsTrigger = true,
                Layer = layer,
                CollidesWith = mask,
            }
        );

        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(5, 0)));
        world.AddComponent(player, Velocity2D.Zero);
        world.AddComponent(player, new CharacterController2D(1, 1, gravityScale: 0f));
        return (world, player, trigger);
    }

    [Fact]
    public void Update_ControllerEntersAndLeavesTrigger_ShouldRaiseEnterStayExit()
    {
        var (world, player, trigger) = TriggerSetup();
        var system = new CharacterControllerSystem(world, Vector2.Zero);
        var enters = 0;
        var stays = 0;
        var exits = 0;
        system.OnTriggerEnter += (c, t) =>
        {
            Assert.Equal((player, trigger), (c, t));
            enters++;
        };
        system.OnTriggerStay += (_, _) => stays++;
        system.OnTriggerExit += (_, _) => exits++;

        system.Update(0.016f);
        Assert.Equal((0, 0, 0), (enters, stays, exits));

        world.AddComponent(player, new Transform2D(new Vector2(0.5f, 0)));
        system.Update(0.016f);
        system.Update(0.016f);
        Assert.Equal((1, 2, 0), (enters, stays, exits));

        world.AddComponent(player, new Transform2D(new Vector2(5, 0)));
        system.Update(0.016f);
        Assert.Equal((1, 2, 1), (enters, stays, exits));
    }

    [Fact]
    public void Update_TriggerDestroyed_ShouldRaiseExit()
    {
        var (world, player, trigger) = TriggerSetup();
        world.AddComponent(player, new Transform2D(new Vector2(0.5f, 0)));
        var system = new CharacterControllerSystem(world, Vector2.Zero);
        var exits = 0;
        system.OnTriggerExit += (_, _) => exits++;

        system.Update(0.016f);
        world.DestroyEntity(trigger);
        system.Update(0.016f);

        Assert.Equal(1, exits);
    }

    [Fact]
    public void Update_TriggerOnNonMatchingLayer_ShouldNotRaiseEvents()
    {
        var (world, player, _) = TriggerSetup(layer: 1, mask: 1u << 1);
        world.AddComponent(player, new Transform2D(new Vector2(0.5f, 0)));
        world.AddComponent(
            player,
            new CharacterController2D(1, 1, gravityScale: 0f, layer: 0, collidesWith: 1u)
        );
        var system = new CharacterControllerSystem(world, Vector2.Zero);
        var enters = 0;
        system.OnTriggerEnter += (_, _) => enters++;

        system.Update(0.016f);

        Assert.Equal(0, enters);
    }

    [Fact]
    public void Update_LandingOnFloor_ShouldReportContactWithEntityAndNormal()
    {
        var world = new World();
        var floor = world.CreateEntity();
        world.AddComponent(floor, new Transform2D(new Vector2(0, 0)));
        world.AddComponent(floor, new BoxCollider2D(10, 1));
        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(new Vector2(0, 0.9f)));
        world.AddComponent(player, Velocity2D.Zero);
        world.AddComponent(player, new CharacterController2D(1, 1));
        var system = new CharacterControllerSystem(world, new Vector2(0, -20));
        var raised = new List<CharacterControllerSystem.Contact>();
        system.OnContact += raised.Add;

        system.Update(1f / 60f);

        Assert.Contains(
            system.Contacts,
            c => c.Controller == player && c.Other == floor && c.Normal == Vector2.UnitY
        );
        Assert.Equal(system.Contacts.Count, raised.Count);
    }

    // ── Long frames ───────────────────────────────────────────────────────────

    private static Entity CreateBox(World world, Vector2 position, BoxCollider2D collider)
    {
        var box = world.CreateEntity();
        world.AddComponent(box, new Transform2D(position));
        world.AddComponent(box, collider);
        return box;
    }

    private static Entity CreatePlayer(World world, Vector2 position, Vector2 velocity)
    {
        var player = world.CreateEntity();
        world.AddComponent(player, new Transform2D(position));
        world.AddComponent(player, new Velocity2D(velocity));
        world.AddComponent(player, new CharacterController2D(1, 1));
        return player;
    }

    [Theory]
    [InlineData(0.35f)]
    [InlineData(1f)]
    [InlineData(5f)]
    public void Update_LongFrameWhileStanding_ShouldStayOnThinFloor(float deltaTime)
    {
        var world = new World();
        CreateBox(world, Vector2.Zero, new BoxCollider2D(10, 0.1f));
        var player = CreatePlayer(world, new Vector2(0, 0.55f), Vector2.Zero);
        var system = new CharacterControllerSystem(world, new Vector2(0, -30));

        system.Update(deltaTime);

        Assert.Equal(0.55f, world.GetComponent<Transform2D>(player).Position.Y, 0.001f);
        Assert.True(world.GetComponent<CharacterController2D>(player).IsGrounded);
    }

    [Fact]
    public void Update_LongFrameWhileFalling_ShouldLandOnOneWayPlatform()
    {
        var world = new World();
        CreateBox(world, Vector2.Zero, new BoxCollider2D(10, 0.1f) { OneWay = true });
        var player = CreatePlayer(world, new Vector2(0, 3), new Vector2(0, -20));
        var system = new CharacterControllerSystem(world, new Vector2(0, -30));

        system.Update(0.5f);

        Assert.Equal(0.55f, world.GetComponent<Transform2D>(player).Position.Y, 0.001f);
    }

    [Theory]
    [InlineData(10f, 1f)]
    [InlineData(-10f, 1f)]
    [InlineData(500f, 1f / 60f)]
    [InlineData(1_000_000f, 1f / 60f)]
    public void Update_LongHorizontalMove_ShouldNotPassThroughThinWall(float speed, float deltaTime)
    {
        var world = new World();
        CreateBox(world, new Vector2(3, 0), new BoxCollider2D(0.1f, 10));
        CreateBox(world, new Vector2(-3, 0), new BoxCollider2D(0.1f, 10));
        var player = CreatePlayer(world, Vector2.Zero, new Vector2(speed, 0));
        var system = new CharacterControllerSystem(world, Vector2.Zero);

        system.Update(deltaTime);

        Assert.InRange(world.GetComponent<Transform2D>(player).Position.X, -2.451f, 2.451f);
    }

    [Fact]
    public void Update_LongFrame_ShouldRaiseEachContactOnce()
    {
        var world = new World();
        var floor = CreateBox(world, Vector2.Zero, new BoxCollider2D(100, 1));
        var player = CreatePlayer(world, new Vector2(0, 1), new Vector2(10, 0));
        var system = new CharacterControllerSystem(world, new Vector2(0, -30));
        var raised = new List<CharacterControllerSystem.Contact>();
        system.OnContact += raised.Add;

        system.Update(1f);

        var contact = Assert.Single(raised);
        Assert.Equal(new CharacterControllerSystem.Contact(player, floor, Vector2.UnitY), contact);
        Assert.Equal(10f, world.GetComponent<Transform2D>(player).Position.X, 0.01f);
    }

    [Fact]
    public void Update_OrdinaryFrame_ShouldIntegrateInOneMove()
    {
        var world = new World();
        var player = CreatePlayer(world, Vector2.Zero, new Vector2(6, 12));
        var system = new CharacterControllerSystem(world, new Vector2(0, -30));

        system.Update(1f / 60f);

        // One semi-implicit step: velocity first (12 - 30/60 = 11.5), then position.
        var position = world.GetComponent<Transform2D>(player).Position;
        Assert.Equal(0.1f, position.X, 0.00001f);
        Assert.Equal(11.5f / 60f, position.Y, 0.00001f);
    }
}
