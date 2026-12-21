using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>The facts available when a replacement reads a hypothetical damage event.</summary>
internal sealed record PaymentDamageView(Player Payer, int Life, Lazy<ManaCharacteristics?> LayerView)
{
    internal int LifeOf(Player player) => ReferenceEquals(Payer, player) ? Life : player.LifeTotal;

    internal bool Controls(Player player, Permanent source) =>
        LayerView.Value is not { } projection ? ReferenceEquals(player, source.Controller)
        : projection.IsKnown(source.Ref, CharacteristicSet.Controller)
            && projection.View.TryGet(source.Ref, out var row) && row.Controller == player.Ref;

    internal bool ControlsCreature(Player player)
    {
        if (LayerView.Value is not { } projection)
            return player.Zones.Battlefield.GetCards().Creatures().Any();
        var view = projection.View;
        for (var i = 0; i < view.Board.Objects.Length; i++)
        {
            if (view.Board.Objects[i].Zone != ZoneType.Battlefield
                || !projection.IsKnown(i, CharacteristicSet.Controller | CharacteristicSet.Types)) continue;
            var row = view.Row(i);
            if (row.Controller == player.Ref && row.Types.Contains(CardType.Creature)) return true;
        }
        return false;
    }
}

/// <summary>Life loss and finite resources belonging to the same replacement order.</summary>
internal sealed record PaymentDamagePath(int LifeLost, ImmutableSortedDictionary<int, int> ShieldUse)
{
    internal static PaymentDamagePath Opening { get; } = new(0, ImmutableSortedDictionary<int, int>.Empty);
    internal string Key => LifeLost + "/" + string.Join(",", ShieldUse.Select(use => $"{use.Key}={use.Value}"));
}
