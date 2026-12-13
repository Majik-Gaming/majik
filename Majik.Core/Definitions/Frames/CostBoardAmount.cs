using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public enum CostBoardScope { Own, All, Opponents }
public enum CostBoardMeasure { Count, Power, ManaValue }
internal enum CostKeyword { None, Affinity, Undaunted }

/// <summary>The live quantity multiplied by the generic reduction (CR 601.2f).</summary>
public sealed record CostBoardAmount(
    CostBoardScope Scope, CostBoardMeasure Measure, CostSpellFilter? Filter = null, int? MinimumPower = null)
{
    internal int Read(ICard spell, Player caster, IEnumerable<Player>? players)
    {
        if (Scope == CostBoardScope.Own) return Math.Max(0, OnBattlefield(caster, spell));
        if (players is null)
            throw new InvalidOperationException($"Pricing {spell.Name} requires the player roster.");

        var total = 0;
        foreach (var player in players)
        {
            if (player.HasLost || (Scope == CostBoardScope.Opponents && ReferenceEquals(player, caster))) continue;
            // Undaunted counts opponents themselves (CR 702.125), even with empty battlefields.
            total += Filter is null ? 1 : OnBattlefield(player, spell);
        }
        return Math.Max(0, total);
    }

    private int OnBattlefield(Player player, ICard spell)
    {
        var cards = player.Zones.Battlefield.CardsView;
        var total = 0;
        for (var i = 0; i < cards.Count; ++i)
        {
            var permanent = cards[i];
            IReadOnlySet<ManaColor>? colors = null;
            if (permanent.InstanceId == spell.InstanceId || !Filter!.Matches(permanent, ref colors)) continue;
            var power = permanent is Permanent p && (Measure == CostBoardMeasure.Power || MinimumPower.HasValue)
                ? p.GetEffectivePower() : 0;
            if (MinimumPower is { } minimum && power < minimum) continue;
            total += Measure switch
            {
                CostBoardMeasure.Power => power,
                CostBoardMeasure.ManaValue => ((Card)permanent).ManaCostValue.TotalValue,
                _ => 1,
            };
        }
        return total;
    }
}
