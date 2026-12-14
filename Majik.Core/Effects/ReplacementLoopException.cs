namespace Majik.Core.Effects;

/// <summary>
/// CR 614.5 — one event took more replacement steps than any real event can: a
/// replacement that applies again and again under a new identity. The bus throws
/// this instead of never returning.
/// </summary>
internal sealed class ReplacementLoopException(string message) : InvalidOperationException(message);
