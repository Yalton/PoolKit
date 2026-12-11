using Godot;
using System.Collections.Generic;

namespace PoolKit;

/// <summary>
/// Object-pool autoload. Hot spawns (particles, etc.) acquire pre-warmed instances
/// from these pools instead of allocating per-spawn.
/// </summary>
public partial class ObjectPools : Node
{
    // Initial budget (tunable via [Export]). Pre-warmed on demand via prewarm_all().
    [Export] public int ParticleBudget { get; set; } = 200;

    /// <summary>Scene the particle pool instantiates. Must be set by the host project.</summary>
#nullable enable
    [Export] public PackedScene? ParticleScene { get; set; }
#nullable restore

    private const string ModuleName = "ObjectPools";

    // The pool — concrete instance. Initialised in _Ready after autoload registration.
#nullable enable
    private ParticlePool? _particlePool;
#nullable restore

    public static ObjectPools Instance { get; private set; } = null!;

    public override void _EnterTree()
    {
        Instance = this;
        GD.Print("[PoolKit] live");
        base._EnterTree();
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null!;
        base._ExitTree();
    }

    public override void _Ready()
    {
        ProcessMode = Node.ProcessModeEnum.Always;

        // A module must not crash a host that has not configured an optional
        // feature: skip building the particle pool (with a warning) rather than
        // instantiating a pool whose _Create() has nothing to instantiate.
        if (ParticleScene == null)
        {
            Log.Warning(ModuleName, "ParticleScene is not set; particle pool will not be built.");
        }
        else
        {
            _particlePool = new ParticlePool(this, ParticleBudget, ParticleScene);
        }

        Log.Info(ModuleName, $"ObjectPools initialized — Particle={ParticleBudget}");
    }

    #pragma warning disable IDE1006
    // Pre-warm hook, callable from host round/level-start logic. Parameterless,
    // populates each pool to its budget.
    public void prewarm_all()
    {
        _particlePool?.PreWarm();
        Log.Info(ModuleName, "Pools pre-warmed.");
    }

    // snake_case public API (callable from C# AND GDScript).
#nullable enable
    public Node? get_particle() => _particlePool?.Acquire();
#nullable restore
    public void release_particle(Node node) => _particlePool?.Release(node);
    #pragma warning restore IDE1006
}

/// <summary>
/// Generic abstract pool. Subclass and override _Create() with a typed factory.
/// Pooled types implement <see cref="IPoolable"/> so Release() can reset them —
/// this replaces the original's duck-typed reflective method lookup + call.
/// </summary>
public abstract class Pool<T> where T : Node
{
    protected readonly Node _owner;          // Pool owner — parent of all in-pool nodes.
    protected readonly int _budget;          // Initial pre-warm count (lazy-grow allowed).
    protected readonly Stack<T> _idle = new();
    protected int _grown;                    // Count of lazy-grow allocations beyond budget (for warn log).

    protected Pool(Node owner, int budget)
    {
        _owner = owner;
        _budget = budget;
    }

    /// <summary>Subclass must instantiate one fresh node (e.g., PackedScene.Instantiate&lt;T&gt;()).</summary>
    protected abstract T _Create();

    public void PreWarm()
    {
        for (int i = _idle.Count; i < _budget; i++)
        {
            var n = _Create();
            n.ProcessMode = Node.ProcessModeEnum.Disabled;
            _owner.AddChild(n);
            // Move out of scene-tree visibility but keep alive — children of the
            // pool owner survive scene transitions.
            _idle.Push(n);
        }
    }

    public T Acquire()
    {
        // 2026-05-18: detach pooled nodes from _owner before returning so callers
        // can AddChild() to a different parent (spawn site, weapon node, etc.).
        // Without the detach, Godot rejected the AddChild with:
        //   "Can't add child '@X@N' to 'Y', already has a parent 'ObjectPools'."
        // This produced cascading spawn failures during gameplay (every projectile
        // + every impact-effect particle). The Release branch already
        // symmetrically reparents nodes back to _owner.
        T node;
        if (_idle.Count > 0)
        {
            node = _idle.Pop();
            node.ProcessMode = Node.ProcessModeEnum.Inherit;
        }
        else
        {
            // Lazy-grow safety net + warning log: the pool still serves past its
            // budget rather than returning null — a caller getting a null spawn
            // is worse than an under-budgeted pool growing a little.
            _grown++;
            Log.Warning("ObjectPools",
                $"Pool<{typeof(T).Name}> exhausted — allocating beyond budget ({_grown} extra). Budget tuning needed.");
            node = _Create();
            _owner.AddChild(node);
        }

        // Detach from _owner so caller's AddChild succeeds. RemoveChild is a no-op
        // if the node was somehow already orphaned (defensive).
        if (node.GetParent() == _owner)
        {
            _owner.RemoveChild(node);
        }

        // Re-show pooled sprites — Release sets Visible=false to prevent the
        // "frozen carcass at last on-screen position" bug when the pool path
        // is taken instead of QueueFree (see Release comment below).
        if (node is CanvasItem ci) ci.Visible = true;
        return node;
    }

    public void Release(Node node)
    {
        if (node is not T typed) return;

        // Double-release guard: releasing a node that is already sitting idle would
        // push it onto the idle stack a second time, letting Acquire() hand the
        // same node out to two callers simultaneously.
        if (_idle.Contains(typed)) return;

        if (typed is IPoolable poolable) poolable.Reset();
        typed.ProcessMode = Node.ProcessModeEnum.Disabled;

        // Hide the pooled sprite. Without this, nodes released to the pool leave
        // their last-frame sprite rendered at world position until the pool
        // re-acquires the node. Match-end clear_level surfaced this as "frozen
        // bullets in mid-air" on the host (2026-05-26 playtest). Acquire
        // symmetrically flips Visible back to true.
        if (typed is CanvasItem ci) ci.Visible = false;

        // Detach from current parent (the spawn site) and re-parent to the pool owner.
        if (typed.GetParent() != null && typed.GetParent() != _owner)
        {
            typed.GetParent().RemoveChild(typed);
            _owner.AddChild(typed);
        }
        _idle.Push(typed);
    }
}

/// <summary>
/// Particle pool. _Create() instantiates the host-supplied <see cref="ObjectPools.ParticleScene"/> —
/// a generic PackedScene, typically a one-shot particle emitter set up so each emit
/// completes naturally and the node goes idle ready to be re-acquired. Per-emit
/// customisation (texture, color, position) is applied by callers after Acquire().
/// </summary>
public class ParticlePool : Pool<Node>
{
    private readonly PackedScene _scene;

    public ParticlePool(Node owner, int budget, PackedScene scene) : base(owner, budget)
    {
        _scene = scene;
    }

    protected override Node _Create() => _scene.Instantiate<Node>();
}
