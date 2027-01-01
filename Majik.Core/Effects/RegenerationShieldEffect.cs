using Majik.Core.Cards;

namespace Majik.Core.Effects;

/// <summary>
/// CR 701.19 — Regeneration shield. Replacement effect that consumes the
/// next destroy of the target permanent: instead, tap it, remove all
/// damage, and remove it from combat. Single-use (OneShot=true).
///
/// "Remove from combat" semantics (CR 701.19c): the regenerated permanent is
/// removed from the game's combat
/// (<see cref="Majik.Core.Combat.CombatState"/>) so an in-combat
/// target gate (Eiganjo, Seat of the Empire's channel) stops treating it as a
/// legal "attacking or blocking creature".
/// </summary>
public sealed class RegenerationShieldEffect : IReplacementEffect<DestroyIntent>, IReplacementSource
{
    Majik.Core.Cards.ICard? IReplacementSource.Source => _target;

    public DestroyIntent? Preview(DestroyIntent intent, IReadOnlyList<object> history) => null;

    public string? Instead(DestroyIntent intent) => "it is regenerated";

    private readonly Permanent _target;
    private readonly bool _stored;
    internal bool IsStored => _stored;

    public RegenerationShieldEffect(Permanent target) : this(target, stored: false) { }

    internal RegenerationShieldEffect(Permanent target, bool stored)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _stored = stored;
    }

    public bool OneShot => true;
    public object? Tag => this;

    public bool Applies(DestroyIntent intent, IReadOnlyList<object> history) =>
        !intent.NoRegeneration && ReferenceEquals(intent.Target, _target);

    public DestroyIntent? Replace(DestroyIntent intent, IReadOnlyList<object> history)
    {
        if (intent.Consequence is { } consequence)
        {
            consequence.Regenerate = _stored;
            return null;
        }
        if (intent.StageRegeneration is { } stage)
        {
            stage(_stored);
            return null;
        }
        if (_stored)
        {
            _target.ConsumeRegenerationShield();
            return null;
        }
        Regenerate(_target);
        return null;
    }

    internal static void Regenerate(Permanent target)
    {
        // CR 701.19a — "its controller taps it".
        Majik.Core.Primitives.Fx.Tap(target, target.Controller);
        // CR 701.19a — remove all damage marked on it; any permanent's creature
        // body (#4352: a land animated into a creature regenerates too).
        target.ClearMarkedDamage();
        // CR 701.19c, 506.4 — a creature that regenerates is removed from
        // combat (combat for the rest of the attackers/blockers continues).
        Majik.Core.Combat.CombatStatus.RemoveFromCombat(target);
    }
}
