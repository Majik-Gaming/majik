namespace Majik.Core.Game;

/// <summary>One interval between the expiry actions of consecutive cleanup steps (CR 514.2–3a).</summary>
internal readonly record struct CleanupLifetime(int Generation)
{
    internal CleanupLifetime Next() => new(Generation + 1);
}
