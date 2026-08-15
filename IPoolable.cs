namespace PoolKit;

/// <summary>
/// Implemented by pooled types so <see cref="Pool{T}"/> can reset them on release.
/// Replaces the duck-typed reflective method lookup and dynamic call the original used —
/// an interface is checkable at compile time and costs no reflection at runtime.
/// </summary>
public interface IPoolable
{
    void Reset();
}
