using Godot;

namespace PoolKit;

/// <summary>
/// Minimal standalone logging shim — routes through Godot's print/push APIs so
/// the addon has no external logger dependency.
/// </summary>
internal static class Log
{
    public static void Debug(string module, string message) => GD.Print($"[PoolKit] [{module}] {message}");
    public static void Info(string module, string message) => GD.Print($"[PoolKit] [{module}] {message}");
    public static void Warning(string module, string message) => GD.PushWarning($"[PoolKit] [{module}] {message}");
    public static void Error(string module, string message) => GD.PushError($"[PoolKit] [{module}] {message}");
}
