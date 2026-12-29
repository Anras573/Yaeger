# Debug Dumps

`DebugDump` writes a folder describing the running game at one moment, so a person or a coding agent
can debug from files instead of watching the window. It is native only.

| File | Contents |
|---|---|
| `summary.md` | The exception after a crash, possible problems, which entities are in view, and any part that could not be written |
| `screenshot.png` | The frame as drawn, including UI and any open editor overlay |
| `world.json` | Every entity and component, one entity per line |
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
- a component added to an entity after it was destroyed
- a `CameraFollow` whose target is gone, a non-positive `Camera2D` zoom, several cameras, or 3D
  meshes without a `Camera3D`

They are hints: a game may do any of these on purpose. The section is left out when nothing is found.

**In view** counts the drawn entities the active camera can see and names the others. Text, UI and
particles are not counted, nor are meshes without `Aabb3D` bounds.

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

## Limits

- State held inside systems, such as physics contacts or live particles, is not included; only
  components are.
- A dump is one moment, not a replay.
- A crash that isn't a .NET exception, such as a stack overflow or a fault inside a graphics driver,
  writes nothing.

## See it in action

Press **F9** in [`Samples/Platformer`](../Samples/Platformer) or
[`Samples/SponzaNight`](../Samples/SponzaNight), or set `YAEGER_DUMP` for either.
