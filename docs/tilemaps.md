# Tilemaps

A tilemap describes a level as a rectangular grid of tile indices referencing a shared
tileset texture, instead of one entity per tile. The engine provides:

- **`Tileset`** — a texture divided into a uniform grid of equally-sized tiles, with
  per-tile UV lookup (`GetTileUv`). Uses the same UV math as `SpriteSheet`.
- **`Tilemap`** — an ECS component holding the grid (`Width` × `Height` tile indices),
  the tile size in world units, and a tint. Pair it with a `Transform2D`.
- Rendering via **`UnifiedRenderSystem`** — tilemaps are drawn in the same
  `RenderLayer`-sorted pass as sprites and text, and all tiles of a map share the
  tileset texture, so each map renders in as few draw calls as the batched renderer
  allows — typically one (the renderer flushes every 1 000 quads, so a very large
  visible region can span multiple batches).

## Coordinate conventions

- The entity's `Transform2D.Position` is the **bottom-left corner** of the map in world
  space.
- Tile indices are stored row-major with **row 0 at the top** of the map — the same
  order the grid reads when written as text or exported from editors such as Tiled.
- Cell `(column, row)` therefore occupies the world-space cell whose bottom-left corner
  is `(column * TileSize.X, (Height - 1 - row) * TileSize.Y)` relative to the entity's
  position.
- `Tilemap.EmptyTile` (`-1`) marks an empty cell; nothing is rendered for it.

## Usage

```csharp
var tileset = new Tileset("Assets/tiles.png", columns: 8, rows: 4);

// 6 wide, 3 high; row 0 is the top row.
var tilemap = new Tilemap(
    tileset,
    width: 6,
    height: 3,
    tiles:
    [
        -1, -1, -1, -1, -1, -1,
        -1, -1,  4,  5, -1, -1,
         0,  1,  1,  1,  1,  2,
    ]
);

var level = world.CreateEntity("level");
world.AddComponent(level, new Transform2D(new Vector2(0f, 0f)));
world.AddComponent(level, tilemap);
world.AddComponent(level, new RenderLayer(0)); // background layer
```

Edit cells at runtime with `SetTile` / `GetTile`:

```csharp
tilemap.SetTile(column: 2, row: 1, tileIndex: 7);
tilemap.SetTile(column: 2, row: 1, Tilemap.EmptyTile); // clear the cell
```

The tile array is shared between copies of the component (like `Animation.Frames`), so
mutating a copy retrieved from the `World` updates the rendered map without re-adding
the component.

### Layering

Use multiple tilemap entities with different `RenderLayer` values for
background/foreground layers. Layer ordering is shared with sprites and text, so a
player sprite on layer 1 renders between a background map on layer 0 and a foreground
map on layer 2.

### Culling

When a `Camera2D` is active (a `UnifiedRenderSystem` constructed with a `Window` and a
camera entity present), only the tiles intersecting the camera's visible span are
submitted each frame. Maps with a rotated `Transform2D` fall back to submitting every
tile (conservative — never culls a visible tile).

### Submission cost and the UV table

A tile's UV rectangle (including the half-texel inset against the texture size) depends only on
its index in the tileset, not on where it sits in a map. `UnifiedRenderSystem` therefore keeps
one small UV table per distinct tileset — one entry per tile in the tileset, shared by every map
that uses it — and a visible cell is a single table lookup. Editing a map (`SetTile`, or writing
`Tiles` directly) needs no invalidation, and the per-frame cost depends only on the tiles that
are visible, never on the size of the map. The table is rebuilt when the texture's size changes
(async load in the browser, hot reload).

A tile index outside the tileset (only possible by writing `Tiles` directly; `SetTile` validates)
throws `ArgumentOutOfRangeException` when that cell is drawn.

Visible tiles are submitted through
`IRenderSurface.SubmitQuad(center, xAxis, yAxis, texturePath, uvMin, uvMax, color)`: the
map transform's basis vectors are stepped across the grid, so no `Matrix4x4` is built or
multiplied per tile. Surfaces that don't override it get a default that builds the
equivalent matrix. Measure with `dotnet run --project Samples/Benchmarks -- tilemap`.

## Scenes and prefabs

`Tilemap` is registered with `ComponentRegistry.RegisterEngineComponents()` under the
type id `"Tilemap"`, so tilemaps load from prefab/scene JSON and round-trip through
`SceneSaver`:

```json
{
  "type": "Tilemap",
  "texturePath": "Assets/tiles.png",
  "columns": 8,
  "rows": 4,
  "width": 6,
  "height": 3,
  "tileWidth": 1.0,
  "tileHeight": 1.0,
  "tiles": [-1, -1, -1, -1, -1, -1, -1, -1, 4, 5, -1, -1, 0, 1, 1, 1, 1, 2],
  "tint": [255, 255, 255, 255]
}
```

`rows` defaults to `1`, `tileWidth`/`tileHeight` default to `1.0`, `tiles` defaults to
an all-empty map, and `tint` defaults to white when absent.

## Collision

Mark which tileset tiles are solid via `Tileset`'s `solidTileIndices` constructor parameter,
then pair the tilemap with a `PhysicsWorld2D`:

```csharp
// Tile indices 0 and 1 are solid ground/wall tiles; everything else (including -1) is not.
var tileset = new Tileset("Assets/tiles.png", columns: 8, rows: 4, solidTileIndices: [0, 1]);
var tilemap = new Tilemap(tileset, width: 20, height: 10, tiles: levelTiles);

var level = world.CreateEntity("level");
world.AddComponent(level, new Transform2D(Vector2.Zero));
world.AddComponent(level, tilemap);

var physics = new PhysicsWorld2D(world);
```

Every `PhysicsWorld2D.Update` call runs a `TilemapColliderSystem` pass first, which:

- Merges adjacent solid tiles into the fewest axis-aligned rectangles (via
  `TilemapColliderMerger`) and generates one static `BoxCollider2D` entity per rectangle —
  instead of one collider per tile. A flat run of solid floor tiles becomes a single
  collider, so `CollisionDetectionSystem` never picks up a spurious X-axis normal from the
  internal seam between two adjacent tiles (the classic tile-seam "snag").
- Rebuilds those collider entities whenever the tilemap's tile contents change (diffed each
  step), so breaking a tile (`tilemap.SetTile(column, row, Tilemap.EmptyTile)`) updates
  collision within the next physics step.
- Cleans up generated colliders when their owning tilemap entity is destroyed.

Only axis-aligned, unrotated/unscaled tilemaps are supported for collision generation — the
tilemap entity's `Transform2D.Rotation` and `Transform2D.Scale` are ignored (matching
`BoxCollider2D`'s own lack of rotation support). Solidity is defined per tileset tile index,
so `Tilemap.EmptyTile` (`-1`) is always non-solid.

Prefab/scene JSON marks solid tiles via an optional `"solidTiles"` array of tileset tile
indices (not cell positions) — see the `Tilemap` serializer format above.

## Importing from Tiled

`TiledMapLoader` loads a level authored in [Tiled](https://www.mapeditor.org/)'s JSON export
format (`.tmj`) and converts it into a `Scene`, so hand-writing a level's tile grid in code or
JSON is no longer required:

```csharp
var prefabsByName = new Dictionary<string, Prefab>
{
    ["PlayerStart"] = playerPrefab,
    ["Coin"] = coinPrefab,
};

var loader = new TiledMapLoader();
var scene = loader.Load("Assets/Levels/level1.tmj", prefabsByName);

var world = new World();
world.Instantiate(scene);
```

- Each Tiled **tile layer** becomes one entity: a `Transform2D`, a `Tilemap` built from the
  map's tileset, and a `RenderLayer` set to the layer's position in the map's `layers` array
  (later layers draw on top). The layer's `name` becomes the entity's tag.
- Each **object** in an object layer whose Tiled `class` (or legacy `type`) matches a key in
  `prefabsByName` spawns that prefab, positioned at the object's location and tagged with the
  object's `name`. Objects with no matching prefab, or marked `"visible": false` in Tiled, are
  skipped — not every marker needs a corresponding prefab.
- A tileset tile's custom boolean property named `solid` (set in Tiled's tileset editor) marks
  that tile solid for `TilemapColliderSystem`, exactly like the `solidTiles` JSON field above.

This first pass covers a common subset of the format: a single **embedded** tileset per map
(no external `.tsj` references), orthogonal finite maps, and uncompressed tile layer data.
Isometric/hexagonal/infinite maps, multiple tilesets, compressed or Base64-encoded layers,
image layers, and group layers are out of scope — `TiledMapLoader` throws a
`TiledMapLoadException` describing which unsupported feature was hit. It is import-only; there
is no path back out to `.tmj`.

## See it in action

- [`Samples/Platformer`](../Samples/Platformer) — a code-built `Tilemap` with merged collision (`Program.cs`): `dotnet run --project Samples/Platformer/Platformer.csproj`
- Tiled (`.tmj`) import isn't in a sample yet — see `tests/Yaeger.Tests/ECS/TiledMapLoaderTests.cs`.
