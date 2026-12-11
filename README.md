# PoolKit (Godot C# addon)

Node object pooling for Godot 4 / C#: a generic `Pool<T>` base class plus a
ready-to-use `ObjectPools` autoload that manages a particle pool. Hot spawns
acquire pre-warmed instances instead of allocating (and instantiating a
scene) per-spawn. Dependency-free — only `using Godot` / `System`.

## Files

| File | Role |
|------|------|
| `ObjectPools.cs` | `ObjectPools : Node` — the autoload, plus `Pool<T>` (generic base) and `ParticlePool : Pool<Node>` (the concrete particle pool). |
| `IPoolable.cs` | `IPoolable` — implemented by pooled types so `Pool<T>.Release()` can reset them. |
| `Log.cs` | Minimal `GD.Print`/`PushWarning` shim, tagged `[PoolKit]`. |

## Install

```bash
git submodule add git@repo.billbert.co:artifactory/PoolKit.git addons/PoolKit
```

Submodule only: do not copy or edit the kit's files. If you already committed the
folder inline, `git rm -r --cached addons/PoolKit` first; `git submodule add`
refuses a path that is already in the index.

## Wiring

Register the autoload in `project.godot`:

```ini
[autoload]
ObjectPools="*res://addons/PoolKit/ObjectPools.cs"
```

Then subclass `Pool<T>` for anything you spawn often, and reuse instead of
freeing:

```csharp
using Godot;
using PoolKit;

public partial class Spawner : Node
{
    private sealed class BulletPool : Pool<Node3D>
    {
        public BulletPool(Node owner, int budget) : base(owner, budget) { }
        protected override Node3D _Create() => new Node3D();
    }

    private BulletPool _bullets = null!;

    public override void _Ready()
    {
        // The ObjectPools autoload already printed "[PoolKit] live".
        _bullets = new BulletPool(owner: this, budget: 32);
        _bullets.PreWarm();
    }

    public void Fire()
    {
        var b = _bullets.Acquire();
        if (b is null) return;   // budget exhausted
        AddChild(b);
        RemoveChild(b);
        _bullets.Release(b);
    }
}
```

Running the game prints `[PoolKit] live` once, when the autoload enters the
tree.

## Setup

1. Install the submodule (see Install).
2. Register the autoload **script-first** (a single `Node`, no scene):
   ```ini
   [autoload]
   ObjectPools="*res://addons/PoolKit/ObjectPools.cs"
   ```
3. If you want the particle pool, set `ObjectPools.Instance.ParticleScene`
   (or the Inspector `Particle Scene` export) to a `PackedScene`, typically a
   one-shot particle emitter, before calling `prewarm_all()`. If it is left
   unset, `ObjectPools` logs a warning and skips building the particle pool —
   it does not crash.
4. Call `ObjectPools.Instance.prewarm_all()` (or the snake_case alias
   `prewarm_all()`) once, e.g. at round/level start, then acquire/release via
   `get_particle()` / `release_particle(Node)`.
5. For a custom pooled type, subclass `Pool<T>` directly (see
   `PoolKit.demo/TestPool.cs`) and implement `IPoolable` on `T` if it needs
   reset-on-release behaviour.

## API

```csharp
using PoolKit;

// Generic pool of your own type:
public class MyPool : Pool<MyNode>
{
    public MyPool(Node owner, int budget) : base(owner, budget) { }
    protected override MyNode _Create() => new MyNode();
}

var pool = new MyPool(owner: this, budget: 32);
pool.PreWarm();
var n = pool.Acquire();   // detached from owner, ready to AddChild elsewhere
AddChild(n);
// ... use n ...
RemoveChild(n);
pool.Release(n);          // hidden, reset via IPoolable, reparented back to owner
```

GDScript callers use the snake_case autoload API: `prewarm_all()`,
`get_particle()`, `release_particle(node)`.

### Budget-exhaustion contract

`Acquire()` **still serves past its budget rather than returning null.** When
the idle stack is empty it lazily allocates one more instance (logging a
warning through `Log.Warning` each time), so a caller getting a spawn is
prioritised over strict budget enforcement. If your host wants a hard cap
that returns `null` instead, wrap this pool rather than modifying it in
place — that's a policy decision that belongs at the call site.

## Porting caveats

This module is a coupling-cut of sundering's `Autoload/ObjectPools.cs`, not a
straight copy. Two behaviours in it were found by playtesting and are
documented inline with the dates that found them — **do not "simplify" them
away**:

- **`Acquire()` detaches the node from the pool owner before returning it.**
  Without this, Godot rejects the caller's `AddChild` with "node already has
  a parent" — this broke every projectile and impact-effect spawn during
  gameplay in the original.
- **`Release()` sets `Visible = false`.** Without this, released sprites
  freeze on-screen at their last position instead of disappearing —
  surfaced as "frozen bullets in mid-air" during a 2026-05-26 playtest.

Four couplings were cut to make this a standalone, dependency-free module:

1. **Duck-typed `Reset()` → `IPoolable`.** The original checked
   `node.HasMethod("Reset")` and reflectively called it. `Release()` now does
   `if (node is IPoolable poolable) poolable.Reset();` — checkable at compile
   time, no reflection.
2. **Hardcoded scene path → `[Export] PackedScene? ParticleScene`.** The
   original called
   `ResourceLoader.Load<PackedScene>("res://Prefabs/Effects/PoolParticle.tscn")`
   directly, so the module only worked inside sundering's own asset layout.
   `ParticlePool` now takes the `PackedScene` as a constructor argument; if
   `ParticleScene` is unset, `ObjectPools` logs a warning and skips building
   the particle pool rather than crashing.
3. **`DebugLogger` → `Log`.** The three `DebugLogger.RegisterModule` /
   `.Info` / `.Warn` calls are replaced by this module's own `Log` shim.
   `RegisterModule` is dropped entirely — per-module debug registration is
   `DebugLogKit`'s concern, and depending on it would violate PoolKit's
   zero-dependency rule.
4. **`RagdollPool` was deleted, along with `RagdollBudget`, `get_ragdoll()`
   and `release_ragdoll()`.** Its `_Create()` was a placeholder returning a
   bare `new Node()` — it never worked in sundering. Shipping a stub that
   looks functional but silently returns an unusable node is worse than not
   shipping it. If you are porting from sundering and relied on
   `get_ragdoll()`/`release_ragdoll()`, they are not here; build a real
   `Pool<T>` subclass with a working `_Create()` instead.
