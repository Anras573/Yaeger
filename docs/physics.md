# 2D Physics

`PhysicsWorld2D` is the facade for Yaeger's 2D physics: gravity, movement integration,
spatial-hash broadphase, AABB/circle narrowphase, and impulse-based resolution with
positional correction. Construct it with a `World` and step it once per frame:

```csharp
var physics = new PhysicsWorld2D(world, gravity: new Vector2(0, -9.81f));

window.OnUpdate += delta => physics.Update((float)delta);
```

See `CLAUDE.md`'s Physics section for the full component/system rundown (colliders, triggers,
layers/masks, one-way platforms, tilemap collision, `CharacterController2D`). This page covers
three cross-cutting concerns: fixed-timestep stepping, tunneling prevention, and moving
platforms/rider carrying.

## Fixed-timestep stepping

`Update(deltaTime)` doesn't feed `deltaTime` straight into the simulation. Instead it runs a
classic accumulator:

1. `deltaTime` is added to a running total.
2. While that total holds at least one whole `FixedTimeStep` (default 1/120s), the world
   advances by exactly one `FixedTimeStep` and the total is reduced accordingly.
3. Whatever remains (less than one `FixedTimeStep`) carries over to the next `Update` call.

Callers don't change anything about how they call `Update` — pass your frame's own delta, every
frame, same as always. What changes is that the simulation itself always advances in fixed
increments, so two runs of the same scenario fed different frame rates (e.g. 30 fps vs 240 fps)
produce the same sequence of physics steps and the same result, within float tolerance. This is
what makes jump heights, fall speeds, and collision timing frame-rate-independent.

`InterpolationAlpha` exposes how far into the *next*, not-yet-run step the accumulator sits, as
a fraction in `[0, 1)`. `PhysicsWorld2D` doesn't use it internally — it's there for render-side
interpolation between the previous and current physics state, which is the caller's
responsibility (e.g. blend `Transform2D` positions by `Alpha` if you want silky-smooth rendering
at a higher frame rate than the physics step).

### Spiral-of-death guard

If a frame takes an unusually long time (a debugger pause, a huge hitch), the accumulator could
in principle demand a huge burst of catch-up steps — each of which takes time to run, which
delays the next frame, accumulating an ever-growing backlog. `MaxSubSteps` (default 8) caps how
many sub-steps a single `Update` call will run; any accumulated time beyond
`MaxSubSteps * FixedTimeStep` is discarded rather than carried forward. The simulation falls
behind wall-clock time during a sustained hitch instead of trying to fully catch up and making
the hitch worse.

### The zero-delta special case

A `deltaTime` of zero or less runs exactly one step immediately with that raw value, bypassing
the accumulator entirely — there's no future instant for a non-positive delta to accumulate
toward. This keeps single-step call sites (tests that want detection/resolution/events to run
once without elapsing simulated time, or manual single-step invocations) deterministic
regardless of whatever leftover the accumulator is currently holding.

## Tunneling prevention

Collision detection is discrete: it runs *after* movement integration, on whatever position the
body ends up at. A body moving fast enough can, in principle, integrate straight past a thin
obstacle in one step without the two AABBs ever overlapping at a sampled instant — the classic
"tunneling" bug, and a real risk for a fast-falling platformer character landing on a
one-tile-thick platform.

Fixed-timestep sub-stepping alone already narrows the window a lot: at 120 Hz, a given velocity
covers a much smaller distance per step than it would at a low frame rate's single large step.
For everyday platformer speeds this is normally enough. For anything faster, `MovementSystem`
additionally sweeps each dynamic body's planned displacement against solid obstacles before
committing it:

- Only `BoxCollider2D` vs `BoxCollider2D` is covered (no circles) — box-vs-box is the platformer
  case (platforms, walls, tilemap-generated colliders).
- Only dynamic movers are swept, and only against obstacles that are *not* themselves dynamic
  (static bodies, kinematic bodies, or colliders with no `RigidBody2D` at all, which default to
  static). Dynamic-vs-dynamic tunneling is out of scope.
- Triggers and one-way platforms are excluded from the sweep. A trigger isn't meant to block
  movement in the first place; a one-way platform's pass-through direction depends on approach
  velocity in a way that doesn't reduce cleanly to a single swept contact, so it's left to
  discrete detection only (and can itself still be tunneled through by an extreme enough
  velocity — a known limitation).
- Respects the same layer/mask filtering as the rest of the physics pipeline.

The sweep (`SweptAabb`, a Minkowski-sum ray-vs-box test) finds the fraction of the planned
displacement at which the mover would first touch an obstacle. When that fraction is less than
1 (i.e. the naive displacement would pass through it), the actual displacement applied this step
is clamped to just past that contact point — a small fixed overshoot (0.001 world units, not a
fraction of the full displacement, so an extreme velocity can't itself overshoot past a thin
obstacle's far side) so this step's discrete `CollisionDetectionSystem` pass finds a small
genuine overlap and `CollisionResolutionSystem` resolves it normally (impulse, restitution,
friction, positional correction) — instead of the body resting exactly at zero penetration with
its velocity untouched.

Note that only *position* is clamped; velocity is left alone. The actual bounce/stop/slide
response comes from the same step's ordinary discrete resolution, which runs immediately
afterward in the same `PhysicsWorld2D` step — not from the sweep itself.

`CharacterControllerSystem` runs outside this pipeline and takes your frame delta as is, so it has its
own guard: when a controller would move further than its smaller half-extent in one update, the update
is split into shorter moves, each resolved in turn. Ordinary frames stay a single move. Contact flags
such as `IsGrounded` describe the end of the update, `Contacts` lists each surface touched on the way
once, and triggers are only tested where the update ends. One update makes at most 128 moves; at more
extreme speeds the rest of the distance is dropped.

Candidate obstacles come from a region query of the mover's swept AABB (start box ∪ end box)
against the shared broadphase (see below), so cost scales with the colliders near the mover's path,
not with every collider in the world. Obstacles are seen at their start-of-step positions — a
kinematic platform is swept against where it was *before* this step moved it.

## Shared broadphase and performance

All three box-collider consumers — the tunneling sweep, `CollisionDetectionSystem`, and
`CharacterControllerSystem` — go through one persistent spatial index (`BoxBroadphase`):

- **Incremental.** Each step it makes one cheap pass over the box colliders but only re-hashes a
  collider that was added, removed, or whose world AABB changed. Static and tilemap-generated
  geometry is hashed once and then costs nothing per step; movers are re-hashed only when they
  actually move. `PhysicsWorld2D` syncs it before `MovementSystem` (sweep sees start-of-step
  positions) and `CollisionDetectionSystem.Detect` syncs again after movement.
- **Region queries.** `Query(min, max)` returns each overlapping collider once. A collider or query
  region spanning more than 65 536 cells doesn't fail in the controller/standalone systems — it
  falls back to a linear scan. `PhysicsWorld2D` still throws for an oversized *collider* (raise
  `broadphaseCellSize`), as before.
- **Pair generation without a hash set.** Pairs are emitted by querying from each non-static
  collider (each pair exactly once), then sorted by box-store order, so manifold order is
  deterministic and unchanged. Pairs of two `Static` bodies are cached and recomputed only when
  the static geometry changes.
- **`CharacterControllerSystem`** owns its own broadphase (it runs outside `PhysicsWorld2D.Update`),
  synced at the start of each `Update`. Each axis move queries only the controller's swept box;
  candidates are visited in world-query order, and the queried region is re-grown whenever a
  depenetration push or step-up moves the controller out of it, so results match a brute-force
  scan exactly. Pass a
  `broadphaseCellSize` roughly twice the typical collider extent to the constructor if your world
  isn't unit-scale. Moving-platform carrying reads the ground's previous position from the same
  index.
- **No steady-state allocations.** A `PhysicsWorld2D.Update` / `CharacterControllerSystem.Update`
  with no entities created or destroyed allocates zero bytes per step (excluding your own event
  handlers); `PhysicsAllocationTests` enforces it.

`dotnet run -c Release --project Samples/Benchmarks -- physics [boxes]` is a headless benchmark
(500 dynamic boxes over a noisy 200×60 tilemap; one controller among 3 000 static colliders).

## Moving platforms and rider carrying

A moving platform is just a kinematic `BoxCollider2D` entity: give it a `RigidBody2D` created via
`RigidBody2D.CreateKinematic()` and a `Velocity2D`, and `MovementSystem` integrates its position
every step (kinematic bodies are ignored by `GravitySystem` and never impulse-resolved by
`CollisionResolutionSystem`, which treats a kinematic body like a static one — infinite mass,
immovable from the other side's perspective).

That alone isn't enough for a `CharacterController2D` standing on it, though: without extra
help, a character resting on a platform that moves out from under it doesn't move too — its own
velocity is whatever the player's input says (often zero), so the platform simply slides away
underneath. `CharacterControllerSystem` closes this gap with rider carrying:

- Whenever `MoveVertical` resolves a ground contact, it records the contact's entity on
  `CharacterController2D.GroundEntity`.
- At the very start of the next `Update` call, before gravity, before move-and-slide, before
  anything else — if `GroundEntity` is set, the controller's position is shifted by however far
  that entity has moved since the previous step. This displacement comes from a per-entity
  position snapshot the system keeps internally (every collidable entity, not just platforms)
  and refreshes at the end of every `Update` call.
- A stationary ground produces exactly zero displacement, so the carry is unconditionally safe —
  there's no need to distinguish "is this actually a moving platform" from "is this an ordinary
  static floor" before applying it.

Two of the trickier platformer behaviors fall out of this for free, simply because the carry
happens *before* this step's own resolution runs against the (already-carried) position:

- **Riding into a wall pins the rider instead of pushing them through it.** If the carried
  position now overlaps a wall, `MoveHorizontal` depenetrates it the same way it would any other
  embedded overlap — the platform can keep trying to carry the rider forward every step, but the
  wall keeps stopping it at the same spot.
- **A descending platform doesn't cause grounded-state flicker.** Without carrying, a
  controller's own gravity only barely closes the gap to a platform that's *also* falling out
  from under it every step, repeatedly losing and re-acquiring ground contact. With carrying, the
  controller moves down with the platform first, and gravity's small per-step contribution is
  what the usual ground-contact resolution absorbs — exactly as if the ground were stationary.

Call `CharacterControllerSystem.Update` *after* whatever moves the platform in the same frame
(typically `PhysicsWorld2D.Update`, so `MovementSystem` has already integrated the platform's
kinematic velocity) — otherwise the carry is computed against last frame's platform position
instead of this frame's.

### PlatformPath (optional)

`PlatformPath` + `PlatformPathSystem` is a convenience for the common "moves between two or more
points" platform, so games don't have to hand-roll it: give an entity a `PlatformPath` (a list of
waypoints, a speed, and whether to ping-pong or loop) alongside its `Transform2D`/`Velocity2D`/
kinematic `RigidBody2D`, and `PlatformPathSystem.Update` sets its `Velocity2D` towards the current
waypoint every step, advancing (reversing for ping-pong, wrapping for loop) once within an
arrival tolerance. This is entirely optional — nothing about rider carrying depends on it, and a
game is free to drive a kinematic platform's velocity however it wants.

## See it in action

- [`Samples/Platformer`](../Samples/Platformer) — `CharacterController2D`, merged tilemap colliders, one-way and moving platforms (`PlatformPath`): `dotnet run --project Samples/Platformer/Platformer.csproj`
- [`Samples/FeatureGallery/Scenes/BouncingBalls`](../Samples/FeatureGallery/Scenes/BouncingBalls) — impulse-resolved bodies, **Space** toggles the collider debug overlay: `dotnet run --project Samples/FeatureGallery/FeatureGallery.csproj -- --scene "Bouncing Balls"`
