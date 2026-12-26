using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public enum CostZoneScope { Own, All, Opponents }
public enum CostZoneMeasure { Count, Power, ManaValue }

/// <summary>Counts or sums cards in a live zone. A threshold returns one once reached (CR 601.2f).</summary>
public sealed record CostZoneAmount(
    CostZoneScope Scope, CostZoneMeasure Measure, CostSpellFilter? Filter = null,
    int? MinimumPower = null, ZoneType Zone = ZoneType.Battlefield, int? AtLeast = null) : CostAmount
{
    internal override int Read(ICard spell, Player caster, IEnumerable<Player>? players)
    {
        var stopAt = Measure == CostZoneMeasure.Count ? AtLeast : null;
        var total = 0;
        if (Scope == CostZoneScope.Own)
            CountInZone(caster, spell, stopAt, ref total);
        else
        {
            foreach (var player in RequirePlayers(spell, players))
            {
                if (player.HasLost || (Scope == CostZoneScope.Opponents && !ContextOpponents.AreOpposed(caster, player))) continue;
                // Undaunted counts opponents themselves (CR 702.125), even with empty battlefields.
                if (Filter is null) total++;
                else CountInZone(player, spell, stopAt, ref total);
                if (stopAt is { } threshold && total >= threshold) return 1;
            }
        }
        return AtLeast is { } minimum ? (total >= minimum ? 1 : 0) : Math.Max(0, total);
    }

    private void CountInZone(Player player, ICard spell, int? stopAt, ref int total)
    {
        var cards = player.Zones.GetZone(Zone).CardsView;
        for (var i = 0; i < cards.Count; ++i)
        {
            var card = cards[i];
            IReadOnlySet<ManaColor>? colors = null;
            if (card.InstanceId == spell.InstanceId || (Filter is not null && !Filter.Matches(card, ref colors))) continue;
            var power = card is Permanent p && (Measure == CostZoneMeasure.Power || MinimumPower.HasValue)
                ? p.GetEffectivePower() : 0;
            if (MinimumPower is { } minimum && power < minimum) continue;
            total += Measure switch
            {
                CostZoneMeasure.Power => power,
                CostZoneMeasure.ManaValue => CurrentCharacteristics.ManaValue(card),
                _ => 1,
            };
            if (stopAt is { } threshold && total >= threshold) return;
        }
    }
}
