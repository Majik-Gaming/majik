using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Uses the game's damage replacement preview to score proposed combat (CR 510, 615, 616).</summary>
internal static class StandingDamageForecast
{
    internal static bool Active(Player? seat, bool includeSpendable = false) =>
        seat?.Replacements is { } bus
            && (bus.HasStandingDamagePrevention() || includeSpendable && bus.HasSpendableDamageReplacement())
        || HasShieldCounters(seat);

    internal static bool HasShieldCounters(Player? seat) => seat?.Game?.Services.Effects.AnyShieldCounter(seat.Game) == true;

    // A synchronous bot decision compares hypothetical attacks and blocks on one unchanged live board (CR 508–509).
    // Each decision has its own memo and replacements with a spendable shield always forecast as a sequence.
    internal static IDisposable? BeginCombatDecision(Player player)
    {
        var bus = player.Replacements;
        if (bus?.HasStandingDamagePrevention() != true || bus.HasSpendableDamageReplacement() || HasShieldCounters(player))
            return null;
        return bus.CombatDecision = new CombatForecast(bus, bus.CombatDecision);
    }

    internal sealed class CombatForecast(ReplacementBus bus, CombatForecast? previous) : IDisposable
    {
        private readonly Dictionary<(object Dealer, object Recipient, int Assigned, Permanent? Attacker, Permanent? Blocker, bool? WasBlocked), int> _arrival = new();

        // A lookup builds no damage event: a search asks for the same hit many times.
        internal int Arrives(object dealer, object recipient, int assigned, Permanent? attacker, Permanent? blocker, bool? wasBlocked = null)
        {
            var key = (dealer, recipient, assigned, attacker, blocker, wasBlocked);
            if (_arrival.TryGetValue(key, out var amount)) return amount;
            return _arrival[key] = DamageFunnel.IntentFor(recipient, assigned, dealer, combat: true) is { } hit
                ? bus.DamageArriving(hit, attacker is null ? null : new DamageProposal(attacker, blocker, WasBlocked: wasBlocked)) : assigned;
        }

        public void Dispose() => bus.CombatDecision = previous;
    }

    internal static int Arriving(ReplacementBus? bus, object recipient, int assigned, object source, bool combat = false,
        DamageProposal? proposal = null, bool cantBePrevented = false) =>
        bus is null || assigned <= 0 || !bus.MayReplaceDamageTo(recipient) && !Rules.Protection.IsProtectedFrom(recipient, source) ? assigned
        : combat && !cantBePrevented && bus.CombatDecision is { } forecast ? forecast.Arrives(source, recipient, assigned, proposal?.Attacker, proposal?.Blocker, proposal?.WasBlocked)
        : DamageFunnel.IntentFor(recipient, assigned, source, combat) is { } hit ? bus.DamageArriving(cantBePrevented ? hit with { CantBePrevented = true } : hit, proposal) : assigned;

    // CR 601.2c, 603.3d. Keep the announced pool legal while the bots compare the damage that reaches each candidate.
    // One target of several is compared like a single one: each request of a spell or ability asks for its own.
    internal static TargetRequest ForTargetRanking(GameContext game, TargetRequest request)
    {
        if (request is not { MaxTargets: 1, DamageForecastSource: { } source, CopyRetarget: null }
            || !Active(game.Self) && game.Self.Game?.Services.Triggers.HasWatchedSacrifice != true
            || TargetEffect.FixedDamage(game, game.Self, request) is not { } assigned) return request;
        var bus = game.Self.Replacements;
        var spell = request.SourceIsSpell != false;
        var unstoppable = TargetEffect.OfRequest(game, game.Self, request).CantBePrevented;
        Dictionary<object, int>? changed = null;
        HashSet<object>? costly = null;
        foreach (var target in request.LegalCandidates)
        {
            var amount = Arriving(bus, target, assigned, source,
                proposal: spell ? new(SpellTarget: target) : null, cantBePrevented: unstoppable);
            if (amount != assigned) (changed ??= new(ReferenceEqualityComparer.Instance))[target] = amount;
            if (CountedDamageWorth.AdverseSacrifice(game.Self, source, target, assigned, spell))
                (costly ??= new(ReferenceEqualityComparer.Instance)).Add(target);
        }
        if (changed is null && costly is null) return request;
        var reached = request.LegalCandidates.Where(target => (changed?.GetValueOrDefault(target, assigned) ?? assigned) > 0
            && costly?.Contains(target) != true).ToArray();
        // A target it must have is one that is not hurt sooner than the bot itself or a creature of its own.
        if (request.MinTargets > 0 && !Array.Exists(reached, target => Opposes(game.Self, target)) && changed is not null)
            reached = [.. changed.Where(pair => pair.Value == 0 && costly?.Contains(pair.Key) != true).Select(pair => pair.Key)];
        return request with
        {
            FixedDamageForecast = assigned,
            PreviewedDamage = changed,
            CandidatesSynthesized = costly is null && request.CandidatesSynthesized,
            LegalCandidates = reached.Length >= request.MinTargets ? reached : request.LegalCandidates,
        };
    }

    private static bool Opposes(Player self, object target) =>
        (target as Player ?? (target as Permanent)?.Controller) is { } side && ContextOpponents.AreOpposed(self, side);

    // Unblocked, no opponent would be dealt combat damage by it: a greater power is worth nothing on an attack.
    internal static bool HurtsNobody(Permanent creature) => creature.Controller is { Game: { } game } you && Active(you)
        && !game.Players.Any(seat => !seat.HasLost && game.AreOpponents(you.Id, seat.Id)
            && Combat(creature, null, seat, Math.Max(1, creature.CombatDamagePower())) > 0);

    internal static int Combat(Permanent attacker, Permanent? blocker, object recipient, int assigned,
        bool includeSpendable = false)
    {
        var dealer = ReferenceEquals(recipient, attacker) && blocker is not null ? blocker : attacker;
        if (assigned <= 0 || attacker.Controller?.Replacements is not { } bus
            || !ShieldCounter.Protects(recipient) && !bus.HasStandingDamagePrevention()
                && (!includeSpendable || !bus.HasSpendableDamageReplacement() && !bus.Has<DamageIntent>()
                    && !Rules.Protection.IsProtectedFrom(recipient, dealer)))
            return assigned;
        return bus.CombatDecision is { } forecast ? forecast.Arrives(dealer, recipient, assigned, attacker, blocker)
            : Arriving(bus, recipient, assigned, dealer, combat: true, new DamageProposal(attacker, blocker));
    }

    internal static bool RemovesRedirectedDefender(Permanent attacker, object defender) =>
        attacker.Controller is { Replacements: { } bus } you && bus.HasDamageRedirection()
        && DamageFunnel.IntentFor(defender, attacker.CombatDamagePower(), attacker, combat: true) is { } hit
        && bus.PreviewSingleDamage(hit, new DamageProposal(attacker, null)) is
            { TargetCreature: { Controller: { } controller } sink } moved
        && !ReferenceEquals(defender, sink) && ContextOpponents.AreOpposed(you, controller)
        && IsLethal(moved, sink);

    // CR 509.1, 510.1: if the only incoming hit lands harmlessly on another creature,
    // retain a blocker that could neither trade nor prevent the loss of a permanent.
    internal static BlockPlan SpareChumpBlock(GameContext game, IReadOnlyList<Permanent> attackers, BlockPlan plan)
    {
        if (attackers is not [var attacker] || plan.Blockers is not [{ Blocker: var blocker }]
            || game.Self.Replacements is not { } bus || !bus.HasDamageRedirection() || bus.HasSpendableDamageReplacement()
            || game.Combat?.DefenderOf(attacker) is not Player defender || defender != game.Self
            || CombatAbilities.HasDoubleStrike(attacker) || CombatAbilities.HasDoubleStrike(blocker)
            || CombatAbilities.HasLifelink(blocker)
            || DamageFunnel.IntentFor(defender, attacker.CombatDamagePower(), attacker, combat: true) is not { } hit) return plan;

        var moved = bus.PreviewSingleDamage(hit, new DamageProposal(attacker, null));
        if (moved is not null && (moved.TargetCreature is not { Controller: { } controller } sink
            || controller != defender || sink == blocker || IsLethal(moved, sink))) return plan;

        var counter = BlockKeywordForecast.BlockerDamage(blocker, attacker);
        if (counter > 0 && (CombatAbilities.HasDeathtouch(blocker)
            || counter + attacker.MarkedDamage >= attacker.GetEffectiveToughness())) return plan;
        return BlockPlan.None;
    }

    private static bool IsLethal(DamageIntent hit, Permanent creature) =>
        !CombatAbilities.HasIndestructible(creature)
        && (hit.Amount + creature.MarkedDamage >= creature.GetEffectiveToughness() || hit.SourceInfo?.Deathtouch == true);

    /// <summary>Damage from an ability that reaches a player (CR 614-616). A shield that is used up may be gone by then, so it
    /// lowers no loss.</summary>
    internal static int ToPlayer(Player player, Permanent source, int amount)
    {
        var hit = BlockChangeValue.DamageHit(player, player, source, amount);
        if (hit.Target != player) return 0;
        return hit.Amount < amount && player.Replacements?.HasSpendableDamageReplacement() == true ? amount : hit.Amount;
    }

    /// <summary>The final recipient and amount. A null attacker denotes a noncombat block-trigger packet.</summary>
    internal delegate (object? Target, int Amount) CombatPreview(Permanent dealer, object recipient, int assigned,
        Permanent? attacker, Permanent? blocker, bool? wasBlocked = null, int strikeStep = 0);

    /// <summary>Reads one projected combat hit by hit. A shield that is used up covers the earlier hits, and one whose permanent
    /// has <paramref name="departed"/> covers no more (CR 611.3b, 615.7).</summary>
    internal static CombatPreview? Preview(Player? player, Func<ICard, bool> departed, bool includeBlockTriggers = false,
        bool includeSpendable = false)
    {
        if (player?.Replacements is not { } bus
            || !includeSpendable && !Active(player) && !(includeBlockTriggers && bus.Has<DamageIntent>())) return null;
        var forecast = bus.HasDamageRedirection() ? null : bus.CombatDecision;
        Func<DamageIntent, DamageProposal?, int, DamageIntent?>? sequence = null;
        return (dealer, recipient, assigned, attacker, blocker, wasBlocked, strikeStep) =>
        {
            if (assigned <= 0) return (recipient, assigned);
            if (attacker is not null && forecast is not null && !bus.HasDepartedDamageReplacement(departed))
                return (recipient, forecast.Arrives(dealer, recipient, assigned, attacker, blocker, wasBlocked));
            if (DamageFunnel.IntentFor(recipient, assigned, dealer, combat: attacker is not null) is not { } hit) return (recipient, assigned);
            sequence ??= bus.PreviewProposedDamageSequence(greatest: false, departed);
            return Outcome(sequence(hit, new DamageProposal(attacker, blocker, WasBlocked: wasBlocked), strikeStep));
        };
    }
    private static (object? Target, int Amount) Outcome(DamageIntent? hit) => (hit?.Target, hit?.Amount ?? 0);
}
