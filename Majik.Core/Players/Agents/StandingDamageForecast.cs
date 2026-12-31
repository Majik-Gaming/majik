using Majik.Core.Cards;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Uses the game's damage replacement preview to score proposed combat (CR 510, 615, 616).</summary>
internal static class StandingDamageForecast
{
    [ThreadStatic] private static CombatForecast? _forecast;

    internal static bool Active(Player? seat) => seat?.Replacements?.HasStandingDamagePrevention() == true;

    // A synchronous bot decision compares hypothetical attacks and blocks on one unchanged live board (CR 508–509).
    // Each decision has its own memo and replacements with a spendable shield always forecast as a sequence.
    internal static IDisposable? BeginCombatDecision(Player player)
    {
        var bus = player.Replacements;
        if (bus?.HasStandingDamagePrevention() != true || !bus.OnlyStandingDamageReplacements()) return null;
        return _forecast = new CombatForecast(bus, _forecast);
    }

    private sealed class CombatForecast(ReplacementBus bus, CombatForecast? previous) : IDisposable
    {
        private readonly Dictionary<(DamageIntent Hit, DamageProposal? Proposal), int> _arrival = new();
        internal ReplacementBus Bus { get; } = bus;

        internal int Arrives(DamageIntent hit, DamageProposal? proposal)
        {
            var key = (hit, proposal);
            if (!_arrival.TryGetValue(key, out var amount)) _arrival[key] = amount = Bus.DamageArriving(hit, proposal);
            return amount;
        }

        public void Dispose() => _forecast = previous;
    }

    internal static int Arriving(ReplacementBus? bus, object recipient, int assigned, object source, bool combat = false,
        DamageProposal? proposal = null) =>
        bus is null || assigned <= 0 || !bus.Has<DamageIntent>() && !Rules.Protection.IsProtectedFrom(recipient, source)
            || DamageFunnel.IntentFor(recipient, assigned, source, combat) is not { } hit
            ? assigned : combat && _forecast is { } forecast && ReferenceEquals(forecast.Bus, bus)
                ? forecast.Arrives(hit, proposal) : bus.DamageArriving(hit, proposal);

    // CR 601.2c. Keep the announced pool legal while the bots compare the damage that reaches each candidate.
    internal static TargetRequest ForTargetRanking(Player self, TargetRequest request)
    {
        if (request is not { MaxTargets: 1, DamageForecastSource: { } source, FixedDamageForecast: { } assigned }
            || self.Replacements is not { } bus) return request;
        Dictionary<object, int>? changed = null;
        foreach (var target in request.LegalCandidates)
        {
            var amount = Arriving(bus, target, assigned, source, proposal: new(SpellTarget: target));
            if (amount != assigned) (changed ??= new(ReferenceEqualityComparer.Instance))[target] = amount;
        }
        if (changed is null) return request;
        var reached = request.LegalCandidates.Where(target => changed.GetValueOrDefault(target, assigned) > 0).ToArray();
        return request with
        {
            PreviewedDamage = changed,
            LegalCandidates = reached.Length >= request.MinTargets ? reached : request.LegalCandidates,
        };
    }

    internal static int Combat(Permanent attacker, Permanent? blocker, object recipient, int assigned)
    {
        var dealer = ReferenceEquals(recipient, attacker) && blocker is not null ? blocker : attacker;
        if (!Active(attacker.Controller)) return assigned;
        return Arriving(attacker.Controller!.Replacements, recipient, assigned, dealer, combat: true,
            new DamageProposal(Attacker: attacker, Blocker: blocker));
    }

    internal static Func<DamageIntent, DamageProposal, DamageIntent?>? Preview(Player? player, Func<ICard, bool>? departed = null)
    {
        if (!Active(player)) return null;
        var bus = player!.Replacements!;
        var sequence = bus.PreviewProposedDamageSequence(greatest: false, departed);
        if (_forecast is not { } forecast || !ReferenceEquals(bus, forecast.Bus)) return sequence;
        return (hit, proposal) =>
        {
            if (departed is not null && bus.HasDepartedDamageReplacement(departed)) return sequence(hit, proposal);
            var amount = forecast.Arrives(hit, proposal);
            return amount == hit.Amount ? hit : hit with { Amount = amount };
        };
    }

    internal static int Combat(Permanent dealer, object recipient, int assigned, Permanent attacker, Permanent? blocker,
        Func<DamageIntent, DamageProposal, DamageIntent?>? preview) =>
        preview is null || assigned <= 0 || DamageFunnel.IntentFor(recipient, assigned, dealer, combat: true) is not { } hit
            ? assigned : preview(hit, new DamageProposal(Attacker: attacker, Blocker: blocker))?.Amount ?? 0;
}
