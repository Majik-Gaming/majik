using Majik.Core.Cards;

namespace Majik.Core.Effects;

/// <summary>
/// CR 614 — "would be destroyed" intent. Regeneration (CR 701.19) and
/// Umbra armor (CR 702.89) replace this. State-based actions (CR 704.5g)
/// and direct destroy effects route the permanent through
/// <see cref="ReplacementBus"/> before commit; if the intent is cancelled
/// (returns null), the destroy is replaced by the regeneration shield's
/// "tap + remove damage + remove from combat" sub-effect.
/// </summary>
public sealed record DestroyIntent(Permanent Target) : IReplaceableEvent
{
    // The stored shield competes with registered effects for this destruction (CR 616.1).
    internal RegenerationShieldEffect? StoredShield { get; init; }
    internal bool ByEffect { get; init; }
    internal bool NoRegeneration { get; init; }
    internal DestructionConsequence? Consequence { get; init; }
    internal Action<bool>? StageRegeneration { get; init; }
    internal Action? StageDamageRemoval { get; init; }

    Majik.Core.Players.Player? IReplaceableEvent.AffectedPlayer => Target.Controller ?? Target.Owner;

    string IReplaceableEvent.Outcome => $"{Target.Name} is destroyed";

    string IReplaceableEvent.CancelledOutcome => $"{Target.Name} is not destroyed";

    int IReplaceableEvent.Preference => 0;

    int IReplaceableEvent.CancelledPreference => 1;
}

/// <summary>Consequences of destruction replacements commit together after the affected players choose.</summary>
internal sealed class DestructionConsequence(Permanent target, ObjectRef? reference, DamageValidity? validity = null)
{
    // CR 800.4a. The spell or ability that destroys has left with its controller.
    internal bool IsAbandoned => validity?.Includes(0) == false;
    internal bool RemoveShield { get; set; }
    internal bool? Regenerate { get; set; }

    internal void Commit()
    {
        if (!target.IsPresentOnBattlefield || target.Ref != reference) return;
        if (RemoveShield) Services.CountersService.Remove(target, Counters.CounterType.Shield);
        if (Regenerate is true) target.ConsumeRegenerationShield();
        else if (Regenerate is false) RegenerationShieldEffect.Regenerate(target);
    }
}
