using System.Collections;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Yaeger.ECS;

/// <summary>
/// Writes every entity and every component in a <see cref="World"/> as JSON for debugging. Unlike
/// <see cref="SceneSaver"/> it needs no registered serializers, includes entity ids, and never
/// fails as a whole: a component that can't be read is reported in place as an <c>error</c>. The
/// output is for reading, not for loading back.
/// </summary>
/// <remarks>
/// Components are read through their instance fields (private ones included), never their
/// properties, so no component code runs and computed values are left out. Collections longer than
/// 32 elements are shortened to their count and first elements. Each entity is written on one line,
/// so the file can be searched line by line.
/// </remarks>
public static class WorldDump
{
    private const int MaxCollectionElements = 32;
    private const int MaxDepth = 8;
    private const int MaxValuesPerComponent = 4000;

    // Relaxed escaping keeps placeholders such as "<World>" readable; the output is never HTML.
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // Types that hold runtime plumbing rather than game state; walking into them is only noise.
    private static readonly string[] OpaqueNamespaces =
    [
        "System",
        "Microsoft",
        "Silk.NET",
        "SkiaSharp",
        "HarfBuzzSharp",
    ];

    /// <summary>Serializes the whole of <paramref name="world"/> to a JSON string.</summary>
    public static string Serialize(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        var stores = world
            .Stores.Where(store => store.Count > 0)
            .Select(store => (Store: store, Name: GetComponentName(store, world.Stores)))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .ToList();
        var entities = world.Entities.OrderBy(entity => entity.Id).ToList();

        var counts = new JsonObject();
        foreach (var (store, name) in stores)
            counts[name] = store.Count;

        var json = new StringBuilder();
        json.Append("{\n\"entityCount\": ").Append(entities.Count);
        json.Append(",\n\"componentCounts\": ").Append(counts.ToJsonString(JsonOptions));
        json.Append(",\n\"entities\": [");
        for (var i = 0; i < entities.Count; i++)
        {
            json.Append(i == 0 ? "\n" : ",\n");
            json.Append(DescribeEntity(world, entities[i], stores).ToJsonString(JsonOptions));
        }
        json.Append("\n]\n}\n");
        return json.ToString();
    }

    private static JsonObject DescribeEntity(
        World world,
        Entity entity,
        List<(IComponentStore Store, string Name)> stores
    )
    {
        var result = new JsonObject { ["id"] = entity.Id };
        if (world.TryGetTag(entity, out var tag))
            result["tag"] = tag;

        var components = new JsonObject();
        foreach (var (store, name) in stores)
        {
            if (!store.TryGetBoxed(entity, out var component))
                continue;

            try
            {
                components[name] = new ValueWriter(world).Write(component, depth: 0);
            }
            catch (Exception ex)
            {
                // A dump is most needed when state is already broken, so one unreadable component
                // is reported in place instead of costing the reader everything else.
                components[name] = new JsonObject
                {
                    ["error"] = $"{ex.GetType().Name}: {ex.Message}",
                };
            }
        }

        result["components"] = components;
        return result;
    }

    internal static JsonObject WriteEntity(World world, Entity entity)
    {
        var result = new JsonObject { ["entity"] = entity.Id };
        if (world.TryGetTag(entity, out var tag))
            result["tag"] = tag;
        // A reference to a destroyed entity is a common bug and invisible from the id alone.
        // Id 0 is default(Entity), i.e. "no entity".
        if (entity.Id != 0 && !world.IsAlive(entity))
            result["destroyed"] = true;
        return result;
    }

    internal static JsonArray WriteVector(Vector2 value) => WriteFloats(value.X, value.Y);

    private static JsonArray WriteFloats(params ReadOnlySpan<float> values)
    {
        var result = new JsonArray();
        foreach (var value in values)
            result.Add(WriteFloat(value));
        return result;
    }

    // JSON has no NaN or infinity, and those are exactly the values worth seeing.
    internal static JsonNode WriteFloat(float value) =>
        float.IsFinite(value) ? value : value.ToString(CultureInfo.InvariantCulture);

    private static string GetComponentName(
        IComponentStore store,
        IReadOnlyList<IComponentStore> allStores
    )
    {
        var type = store.ComponentType;
        var isAmbiguous = allStores.Any(other =>
            other != store && other.ComponentType.Name == type.Name
        );
        return isAmbiguous ? type.FullName ?? type.Name : type.Name;
    }

    /// <summary>Converts one component; holds the cycle and size guards for that component.</summary>
    private sealed class ValueWriter(World world)
    {
        private readonly HashSet<object> _ancestors = new(ReferenceEqualityComparer.Instance);
        private int _valuesWritten;

        public JsonNode? Write(object? value, int depth)
        {
            if (value is null)
                return null;
            if (++_valuesWritten > MaxValuesPerComponent)
                return "<truncated>";

            var type = value.GetType();
            switch (value)
            {
                case string text:
                    return text;
                case bool flag:
                    return flag;
                case float number:
                    return WriteFloat(number);
                case double number:
                    return double.IsFinite(number)
                        ? number
                        : number.ToString(CultureInfo.InvariantCulture);
                case Enum or char or nint or nuint:
                    return value.ToString();
                case Entity entity:
                    return WriteEntity(world, entity);
                case Vector2 v:
                    return WriteVector(v);
                case Vector3 v:
                    return WriteFloats(v.X, v.Y, v.Z);
                case Vector4 v:
                    return WriteFloats(v.X, v.Y, v.Z, v.W);
                case Quaternion q:
                    return WriteFloats(q.X, q.Y, q.Z, q.W);
                case Matrix4x4 m:
                    return WriteFloats(MemoryMarshal.Cast<Matrix4x4, float>(new(ref m)));
                case World:
                    return "<World>";
                case Delegate callback:
                    return $"<delegate {callback.Method.DeclaringType?.Name}.{callback.Method.Name}>";
            }

            if (type.IsPrimitive || value is decimal)
                return JsonNode.Parse(
                    ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture)
                );
            if (depth >= MaxDepth)
                return $"<{type.Name}>";
            if (type.IsValueType)
                return IsOpaque(type) && value is IFormattable formattable
                    ? formattable.ToString(null, CultureInfo.InvariantCulture)
                    : WriteContents(value, type, depth);

            if (!_ancestors.Add(value))
                return $"<cycle {type.Name}>";
            try
            {
                return WriteContents(value, type, depth);
            }
            finally
            {
                _ancestors.Remove(value);
            }
        }

        private JsonNode WriteContents(object value, Type type, int depth)
        {
            // Only arrays and framework collections are enumerated: a custom enumerator would run
            // game code in the middle of a dump.
            var isFrameworkCollection =
                type.Namespace?.StartsWith("System.Collections", StringComparison.Ordinal) == true;
            if (isFrameworkCollection && value is IDictionary dictionary)
                return WriteDictionary(dictionary, depth);
            if ((isFrameworkCollection || type.IsArray) && value is IEnumerable sequence)
                return WriteSequence(sequence, depth);
            if (!type.IsValueType && IsOpaque(type))
                return $"<{type.FullName}>";

            var result = new JsonObject();
            for (var current = type; current is not null; current = current.BaseType)
            {
                var fields = current.GetFields(
                    BindingFlags.Instance
                        | BindingFlags.Public
                        | BindingFlags.NonPublic
                        | BindingFlags.DeclaredOnly
                );
                foreach (var field in fields)
                {
                    if (field.FieldType.IsPointer || field.FieldType.IsFunctionPointer)
                        continue;
                    // TryAdd: a derived class may hide a base field of the same name.
                    result.TryAdd(GetFieldName(field), Write(field.GetValue(value), depth + 1));
                }
            }
            return result;
        }

        private JsonNode WriteSequence(IEnumerable sequence, int depth)
        {
            var elements = new JsonArray();
            var count = 0;
            foreach (var element in sequence)
            {
                if (count++ < MaxCollectionElements)
                    elements.Add(Write(element, depth + 1));
            }
            return Shorten(elements, count);
        }

        private JsonNode WriteDictionary(IDictionary dictionary, int depth)
        {
            var entries = new JsonObject();
            var written = 0;
            foreach (DictionaryEntry entry in dictionary)
            {
                if (written++ == MaxCollectionElements)
                    break;
                var key = entry.Key is Entity entity
                    ? entity.Id.ToString(CultureInfo.InvariantCulture)
                    : entry.Key.ToString() ?? "";
                entries[key] = Write(entry.Value, depth + 1);
            }
            return Shorten(entries, dictionary.Count);
        }

        private static JsonNode Shorten(JsonNode firstElements, int count) =>
            count <= MaxCollectionElements
                ? firstElements
                : new JsonObject { ["count"] = count, ["first"] = firstElements };

        private static bool IsOpaque(Type type) =>
            type.Namespace is { } name
            && OpaqueNamespaces.Any(prefix =>
                name == prefix || name.StartsWith(prefix + ".", StringComparison.Ordinal)
            );

        // Auto-properties and captured primary-constructor parameters are stored in fields named
        // "<Name>k__BackingField" and "<name>P".
        private static string GetFieldName(FieldInfo field) =>
            field.Name.StartsWith('<') && field.Name.IndexOf('>') is > 1 and var end
                ? field.Name[1..end]
                : field.Name;
    }
}
