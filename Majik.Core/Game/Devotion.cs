using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Game;

/// <summary>
/// CR 700.5 — a player's devotion to one or more colors: the number of mana
/// symbols of those colors among the mana costs of permanents that player
/// controls, hybrid and Phyrexian symbols included.
/// </summary>
public static class Devotion
{
    /// <summary>Devotion of <paramref name="player"/> to <paramref name="colors"/>;
    /// 0 for no player or for a value that is not a color.</summary>
    public static int To(Player? player, params ReadOnlySpan<ManaColor> colors) =>
        player is null ? 0 : Count(new BattlefieldCosts(player), colors);

    internal static int To(EffectScope scope, ReadOnlySpan<ManaColor> colors) =>
        Count(new BattlefieldCosts(scope), colors);

    private static int Count(BattlefieldCosts battlefield, ReadOnlySpan<ManaColor> colors)
    {
        var total = 0;
        for (var i = 0; i < battlefield.Count; i++)
            if (battlefield.At(i) is { } cost) total += Symbols(cost, colors);
        return total;
    }

    // The same count can read the live battlefield or the characteristics view under construction (CR 700.5a).
    // The latter has already applied copy and control changes for the layer being decided.
    private readonly ref struct BattlefieldCosts
    {
        private readonly IReadOnlyList<ICard>? _live;
        private readonly EffectScope _scope;
        private readonly ReadOnlySpan<int> _indexes;

        internal BattlefieldCosts(Player player) => _live = player.Zones.Battlefield.CardsView;

        internal BattlefieldCosts(EffectScope scope)
        {
            _scope = scope;
            _indexes = scope.View.Board.IndexesIn(ZoneType.Battlefield);
        }

        internal int Count => _live?.Count ?? _indexes.Length;

        internal ManaCost? At(int index)
        {
            if (_live is { } live) return (live[index] as Permanent)?.CopiableManaCost;
            var row = _scope.View.Row(_indexes[index]);
            return row.Controller == _scope.You && !string.IsNullOrEmpty(row.ManaCost)
                ? ManaCost.Parse(row.ManaCost) : null;
        }
    }

    /// <summary>
    /// CR 700.5 — the mana symbols of <paramref name="cost"/> that are any of
    /// <paramref name="colors"/>, each counted once: a hybrid or Phyrexian
    /// symbol is a symbol of its color or colors (CR 107.4e, 107.4f).
    /// </summary>
    internal static int Symbols(ManaCost cost, ReadOnlySpan<ManaColor> colors)
    {
        var total = 0;
        foreach (var color in colors)
        {
            total += color switch
            {
                ManaColor.White => cost.White,
                ManaColor.Blue => cost.Blue,
                ManaColor.Black => cost.Black,
                ManaColor.Red => cost.Red,
                ManaColor.Green => cost.Green,
                _ => 0,
            };
        }
        foreach (var pip in cost.HybridPips)
            if (colors.Contains(pip.Color1) || colors.Contains(pip.Color2)) total++;
        // A hybrid Phyrexian symbol counts once, for either of its colours.
        for (var i = 0; i < cost.PhyrexianPips.Count; i++)
            if (colors.Contains(cost.PhyrexianPips[i])
                || (i < cost.PhyrexianPartners.Count && colors.Contains(cost.PhyrexianPartners[i]))) total++;
        return total;
    }
}
