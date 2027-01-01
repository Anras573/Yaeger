using System.Numerics;
using System.Text.Json.Nodes;
using Yaeger.ECS;
using Yaeger.Graphics;

namespace Yaeger.Tests.ECS;

public class WorldDumpTests
{
    private struct Health(int current)
    {
        private int _hidden = current * 2;
        public int Current { get; } = current;
        public readonly int Exploding => throw new InvalidOperationException("computed");
    }

    private struct Holder
    {
        public object? Value;
    }

    private sealed class Node
    {
        public Node? Next;
    }

    private static class Other
    {
        public struct Health
        {
            public int Value;
        }
    }

    private static JsonNode Dump(World world) => JsonNode.Parse(WorldDump.Serialize(world))!;

    private static JsonNode DumpValue(object? value)
    {
        var world = new World();
        world.AddComponent(world.CreateEntity(), new Holder { Value = value });
        return Dump(world)["entities"]![0]!["components"]!["Holder"]!["Value"]!;
    }

    [Fact]
    public void Serialize_ShouldIncludeIdTagAndUnregisteredComponent()
    {
        var world = new World();
        var entity = world.CreateEntity("player");
        world.AddComponent(entity, new Health(7));

        var dumped = Dump(world)["entities"]![0]!;

        Assert.Equal(
            """{"id":1,"tag":"player","components":{"Health":{"_hidden":14,"Current":7}}}""",
            dumped.ToJsonString()
        );
    }

    [Fact]
    public void Serialize_ShouldCountEntitiesAndComponents()
    {
        var world = new World();
        world.AddComponent(world.CreateEntity(), new Health(1));
        world.AddComponent(world.CreateEntity(), new Health(2));
        world.CreateEntity();

        var dumped = Dump(world);

        Assert.Equal(3, (int)dumped["entityCount"]!);
        Assert.Equal("""{"Health":2}""", dumped["componentCounts"]!.ToJsonString());
    }

    [Fact]
    public void Serialize_ShouldWriteOneLinePerEntity()
    {
        var world = new World();
        world.AddComponent(world.CreateEntity(), new Transform2D(new Vector2(1, 2)));
        world.CreateEntity();

        var lines = WorldDump.Serialize(world).Split('\n');

        Assert.Equal(2, lines.Count(line => line.StartsWith("{\"id\":")));
    }

    [Fact]
    public void Serialize_ShouldKeepNonFiniteNumbersVisible()
    {
        var world = new World();
        world.AddComponent(world.CreateEntity(), new Transform2D(new Vector2(float.NaN, 1.5f)));

        var transform = Dump(world)["entities"]![0]!["components"]!["Transform2D"]!;

        Assert.Equal("""["NaN",1.5]""", transform["Position"]!.ToJsonString());
    }

    [Fact]
    public void Serialize_ShouldWriteMatricesRowByRow()
    {
        var dumped = DumpValue(Matrix4x4.CreateTranslation(2, 3, 4));

        Assert.Equal("[1,0,0,0,0,1,0,0,0,0,1,0,2,3,4,1]", dumped.ToJsonString());
    }

    [Fact]
    public void Serialize_ShouldMarkReferenceToDestroyedEntity()
    {
        var world = new World();
        var parent = world.CreateEntity("parent");
        world.AddComponent(world.CreateEntity(), new Parent(parent));
        world.DestroyEntity(parent);

        var dumped = Dump(world)["entities"]![0]!["components"]!["Parent"]!;

        Assert.Contains($$"""{"entity":{{parent.Id}},"destroyed":true}""", dumped.ToJsonString());
    }

    [Fact]
    public void Serialize_ShouldShortenLongCollections()
    {
        var dumped = DumpValue(Enumerable.Range(0, 100).ToArray());

        Assert.Equal(100, (int)dumped["count"]!);
        Assert.Equal(32, dumped["first"]!.AsArray().Count);
    }

    [Fact]
    public void Serialize_ShouldWriteDictionaryEntries()
    {
        var dumped = DumpValue(new Dictionary<string, int> { ["a"] = 1 });

        Assert.Equal("""{"a":1}""", dumped.ToJsonString());
    }

    [Fact]
    public void Serialize_ShouldStopAtCycles()
    {
        var node = new Node();
        node.Next = node;

        Assert.Equal("<cycle Node>", (string)DumpValue(node)["Next"]!);
    }

    [Fact]
    public void Serialize_ShouldBoundVeryLargeComponents()
    {
        var grid = Enumerable
            .Range(0, 32)
            .Select(_ => Enumerable.Range(0, 32).Select(_ => new int[32]).ToArray())
            .ToArray();

        Assert.Contains("truncated", DumpValue(grid).ToJsonString());
    }

    [Fact]
    public void Serialize_ShouldReportUnreadableComponentAndKeepTheRest()
    {
        var world = new World();
        var entity = world.CreateEntity();
        // Enumerating a default ImmutableArray throws.
        world.AddComponent(
            entity,
            new Holder { Value = default(System.Collections.Immutable.ImmutableArray<int>) }
        );
        world.AddComponent(entity, new Health(3));

        var components = Dump(world)["entities"]![0]!["components"]!;

        Assert.StartsWith("InvalidOperationException", (string)components["Holder"]!["error"]!);
        Assert.Equal(3, (int)components["Health"]!["Current"]!);
    }

    [Fact]
    public void Serialize_ShouldQualifyComponentsThatShareAName()
    {
        var world = new World();
        var entity = world.CreateEntity();
        world.AddComponent(entity, new Health(1));
        world.AddComponent(entity, new Other.Health { Value = 2 });

        var components = Dump(world)["entities"]![0]!["components"]!.AsObject();

        Assert.Equal(2, components.Count);
        Assert.Equal(2, (int)components[typeof(Other.Health).FullName!]!["Value"]!);
    }
}
