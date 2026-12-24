using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>
/// Legacy test fixture (#5125). Real games apply infect in <see cref="DamageFunnel"/>.
/// Infect changes the results of damage (CR 120.3b, 120.3d, 702.90b-c). Cancelling a
/// damage event here would also suppress triggers, lifelink and any other results.
/// </summary>
public sealed class InfectDamageReplacement : IReplacementEffect<DamageIntent>
{
    public DamageIntent? Preview(DamageIntent intent, IReadOnlyList<object> history) =>
        Instead(intent) is null ? intent : null;

    public string? Instead(DamageIntent intent) =>
        intent.Amount <= 0 ? null
        : intent.TargetPlayer is not null ? "as poison counters instead"
        : intent.TargetCreature is not null && !HasLoyaltyOrDefenseResult(intent) ? "as -1/-1 counters instead"
        : null;

    /// <summary>The keyword marker scanned on the damage source. Matches
    /// the literal stamped by <see cref="KeywordAbility"/> and the
    /// continuous-effect layer (<c>chars.Keywords.Add("Infect")</c>).</summary>
    public const string InfectKeyword = "Infect";

    private static bool HasLoyaltyOrDefenseResult(DamageIntent intent) =>
        intent.TargetPlayer is null && (intent.TargetPlaneswalker is not null || intent.TargetBattle is not null);

    public bool OneShot => false;
    public object? Tag => this;

    /// <summary>
    /// Register a single global Infect damage replacement on the supplied
    /// bus. Idempotent guard left to the caller — call once per game at
    /// bus construction. Returns the registered effect so callers can
    /// unregister it during teardown if they share buses across games.
    /// </summary>
    public static InfectDamageReplacement RegisterGlobal(ReplacementBus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);
        var eff = new InfectDamageReplacement();
        bus.Register<DamageIntent>(eff);
        return eff;
    }

    public bool Applies(DamageIntent intent, IReadOnlyList<object> history)
    {
        if (intent.Amount <= 0) return false;
        // Planeswalker damage falls through — CR 702.90 doesn't cover it.
        if (intent.TargetPlayer == null && intent.TargetCreature == null) return false;
        // A creature that is also a planeswalker or a battle loses its loyalty or defense as well (CR 120.3c, 120.3h):
        // the damage is dealt, and the funnel gives the creature part its counters (CR 120.3d).
        if (HasLoyaltyOrDefenseResult(intent)) return false;
        // CR 608.2h: the funnel reads a source that has left as it last existed.
        return intent.SourceInfo is { } info ? info.PoisonToPlayers : SourceHasInfect(intent.Source);
    }

    public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history)
    {
        var amount = intent.Amount;
        if (amount <= 0) return intent;

        if (intent.TargetPlayer is { } player)
        {
            // CR 702.90b — poison counters instead of life loss. The 10-
            // counter loss is picked up by the PlayerLife SBA on the next
            // pass (CR 704.5c).
            // CR 120.3b — the source's controller gives the player the counters.
            player.AddPoisonCounters(amount, putBy: intent.SourceController, byEffect: false);
            return null;
        }

        if (intent.TargetCreature is { } creature)
        {
            // CR 702.90c — -1/-1 counters instead of marked damage. Layer 7c
            // applies the P/T mod; CR 704.5q +1/+1 ↔ -1/-1 cancellation
            // SBA pairs them off.
            Services.CountersService.Add(
                creature, CounterType.MinusOneMinusOne, amount, replacements: null, byEffect: false,
                putBy: intent.SourceController);
            return null;
        }

        // Defensive — Applies() rejects this shape.
        return intent;
    }

    /// <summary>
    /// Source carries the Infect keyword while on the battlefield. Reads
    /// the layer-system-computed keyword set when an
    /// <see cref="Creature.ActiveEffects"/> service is wired (so grants
    /// like Inkmoth Nexus's animate / Phyresis-style anthems light up),
    /// and falls back to printed <see cref="KeywordAbility"/> markers
    /// otherwise. Sources off the battlefield never satisfy the gate.
    /// </summary>
    internal static bool SourceHasInfect(object? source)
    {
        if (source is not Permanent permanent) return false;
        if (permanent.Zone != ZoneType.Battlefield) return false;

        // Layer system source-of-truth (CR 613) for granted keywords.
        if (permanent.ActiveEffects is { } layers
            && layers.Compute(permanent).Keywords.Contains(InfectKeyword)) return true;

        // Fallback / additive — printed KeywordAbility markers.
        foreach (var ability in permanent.Abilities)
        {
            if (ability is KeywordAbility kw &&
                string.Equals(kw.Keyword, InfectKeyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
