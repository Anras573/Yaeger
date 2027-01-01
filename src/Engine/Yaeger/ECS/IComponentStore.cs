using System.Diagnostics.CodeAnalysis;

namespace Yaeger.ECS;

internal interface IComponentStore
{
    Type ComponentType { get; }

    int Count { get; }

    Entity EntityAt(int denseIndex);

    bool Remove(Entity entity);

    /// <summary>
    /// Boxes a copy of <paramref name="entity"/>'s component, for tooling that walks every store
    /// without knowing the component types. Allocates; not for per-frame use.
    /// </summary>
    bool TryGetBoxed(Entity entity, [NotNullWhen(true)] out object? component);
}
