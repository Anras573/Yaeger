# Debug Dumps

`DebugDump` writes a folder describing the running game at one moment, so a person or a coding agent
can debug from files instead of watching the window. It is native only.

| File | Contents |
|---|---|
| `summary.md` | The exception after a crash, possible problems, which entities are in view, and any part that could not be written |
| `screenshot.png` | The frame as drawn, including UI and any open editor overlay |
| `world.json` | Every entity and component, one entity per line |
| `physics.json` | Contacts and ignored overlaps, when the dump is [given the physics systems](#reading-physicsjson) |
| `draw-calls.json` | What the engine drew in the frame, in order |
| `log.txt` | What the game printed to the console, each line with its UTC time and frame |
| `diagnostics.json` | Frame number and timing, window, active cameras, OpenGL details and pending error |

## Wiring it up

Call `AfterRender` **last** in `OnRender`, and bind a key to `Request`:

```csharp
using Yaeger.Diagnostics;

var debugDump = new DebugDump(window, world);
Keyboard.AddKeyDown(Keys.F9, debugDump.Request);

window.OnRender += delta =>
{
    renderSystem.Render();
    debugDump.AfterRender(delta);
};
```

Games with physics should also hand over the systems they have:

```csharp
debugDump.Physics = physicsWorld; // PhysicsWorld2D
debugDump.CharacterControllers = characterControllerSystem;
```

`Request` writes to `dumps/dump-<timestamp>/` under the current directory; pass `outputDirectory` to
change the parent folder. For a dump at a moment your own code picks, call `Capture(directory)` after
drawing. It returns one message per part that failed.

## Unattended dumps

Set `YAEGER_DUMP` and any game wired as above dumps one frame and closes, with no code changes:

```bash
# Frame 60 (the default)
YAEGER_DUMP=/tmp/dump dotnet run --project Samples/Platformer/Platformer.csproj

# A chosen frame, on a machine without a display. --play skips Platformer's title screen.
YAEGER_DUMP=/tmp/dump@frame:200 xvfb-run -a dotnet run --project Samples/Platformer/Platformer.csproj -- --play
```

The files go straight into that directory, replacing an earlier dump there. A malformed value throws
when `DebugDump` is constructed.

## Crashes

An unhandled exception writes a dump to `dumps/crash-<timestamp>/`, and then the game crashes as it
would have anyway. No extra wiring is needed, but only exceptions thrown after `DebugDump` is
constructed are caught, so construct it right after the window and world.

- With `YAEGER_DUMP` set, a crash before the chosen frame goes into that directory instead.
- `summary.md` starts with the exception and its stack trace.
- `screenshot.png` may be half drawn or show an earlier frame.
- An exception on another thread, or while the window is closing, gets no screenshot, window or OpenGL
  details, because they can't be read safely then.
- An exception your own code catches writes nothing. Call `Capture(directory)` there if you want one.

## Reading `summary.md`

**Possible problems** lists states that usually explain something missing or misplaced, with the
entities affected:

- a transform or velocity that is `NaN` or infinite
- something drawn with zero scale
- a `Sprite`, `SpriteSheet`, `Tilemap` or `MeshHandle` missing a component it needs to be drawn
- a collider without a `Transform2D`, or a dynamic `RigidBody2D` without a `Velocity2D`
- a moving body or character controller whose `Layer` and `CollidesWith` match no collider
- a component added to an entity after it was destroyed
- a `CameraFollow` whose target is gone, a non-positive `Camera2D` zoom, several cameras, or 3D
  meshes without a `Camera3D`

They are hints: a game may do any of these on purpose. The section is left out when nothing is found.

**In view** counts the drawn entities the active camera can see and names the others. Text, UI and
particles are not counted, nor are meshes without `Aabb3D` bounds.

**Latest errors printed** repeats up to ten different messages from `Console.Error`.

**Draw calls** gives the total and each renderer's share. "Nothing was drawn" means either
that the scene has nothing to draw or that no render system ran.

**Physics** counts what `physics.json` lists.

A missing texture file is not listed, because drawing it already throws an exception naming the file.

## Reading `world.json`

```json
{"id":2,"tag":"player","components":{"Transform2D":{"Position":[2.5,2],"Rotation":0,"Scale":[1,1]}}}
```

- Components need no serializer. Their stored fields are written, private ones included; computed
  properties are not, so no component code runs.
- Entity references look like `{"entity":7,"tag":"door"}`, plus `"destroyed":true` when the entity no
  longer exists.
- `NaN` and infinities are written as strings.
- Collections longer than 32 elements become `{"count":784,"first":[…]}`. Very large or deeply nested
  components are cut off with `"<truncated>"` or `"<TypeName>"`.
- A component that can't be read becomes `{"error":"…"}`; the rest of the dump is unaffected.

`WorldDump.Serialize(world)` (in `Yaeger.Core`) returns the same JSON without a window, for example in
a test. It is for reading only; use [`SceneSaver`](scenes.md) for files you want to load again.

## Reading `physics.json`

```json
{"a":{"entity":4,"tag":"crate"},"b":{"entity":9,"tag":"ledge"},"outcome":"PassedOneWay","normal":[0,1],"penetration":0.02,"point":[3,1.5]}
```

- `contacts` holds each pair `PhysicsWorld2D` found touching in its last step, with what it did:

  | `outcome` | Meaning |
  |---|---|
  | `Resolved` | The bodies were pushed apart |
  | `Trigger` | One side is a trigger, so the contact was only reported |
  | `PassedOneWay` | A one-way platform let the other side through |
  | `NoDynamicBody` | Neither side is a dynamic body, so nothing could be pushed |
  | `InvalidNormal` | The contact had no usable direction |

- `controllerContacts` and `controllerTriggers` hold what each `CharacterController2D` touched in its
  last update.
- `overlapsWithoutContact` is the place to look when something falls through something else. It lists
  colliders that overlap now but made no contact, with the `reason`: the `Layer` of one is not in the other's `CollidesWith`,
  a character controller ignores that kind of collider, a one-way platform let it through, or
  something moved after the last physics update. Overlapping static geometry is left out.

Only the moment of the dump counts: once something has fallen clear of the floor, they no longer overlap.
Dump earlier, for example with `YAEGER_DUMP=<dir>@frame:<n>`. If two things you expected to touch are missing,
compare their positions and collider sizes in `world.json`.

## Reading `draw-calls.json`

```json
{"renderer":"Renderer","texture":"Assets/tiles.png","triangles":412}
{"renderer":"Renderer3D","mesh":3,"texture":"Assets/brick.png","triangles":1200,"instances":12}
```

- Each line is one OpenGL draw call, in the order it was made, so a later one can cover an earlier one.
- `mesh` is the `MeshHandle` id in `world.json`. `texture` is empty for a flat colour; for 3D it is the
  material's diffuse texture.
- `triangles` (or `lines`) is per instance. Without `instances`, one copy was drawn.
- 2D quads that share a texture are drawn together, so many calls alternating between the same few
  textures mean that layers or entity order are breaking up the batches.
- After a crash the list covers the crashed frame up to that point, or the frame before if nothing had
  been drawn yet. `frame` says which.
- The editor overlay's panels and OpenGL calls made by the game itself are not listed.

## Reading `log.txt`

```text
11:13:08.133 frame 42 err| OpenGL error after Flush: InvalidOperation
```

- `out` and `err` tell `Console.Out` and `Console.Error` apart. Frame 0 covers setup and the first
  frame; later numbers match `diagnostics.json`.
- The first 500 and last 1,500 lines are kept, so a message printed every frame can't push out the
  startup ones.
- Recording starts when `DebugDump` is constructed, and stops if the game then replaces the writers with
  `Console.SetOut` or `Console.SetError`. Anything printed earlier is missing,
  including the "audio unavailable" warning from `Window.Create`; see `audioSilent` in
  `diagnostics.json` for that.
- Output from native code, such as graphics or audio drivers, bypasses `Console` and is missing too.

## Limits

- State held inside other systems, such as live particles, is not included.
- A dump is one moment, not a replay.
- A crash that isn't a .NET exception, such as a stack overflow or a fault inside a graphics driver,
  writes nothing.

## See it in action

Press **F9** in [`Samples/Platformer`](../Samples/Platformer) or
[`Samples/SponzaNight`](../Samples/SponzaNight), or set `YAEGER_DUMP` for either.
