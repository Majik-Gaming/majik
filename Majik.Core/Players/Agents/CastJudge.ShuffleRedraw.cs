using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

public static partial class CastJudge
{
    private static bool ShuffleRedrawHasAim(GameContext game, ICard card, EffectDef? effect)
    {
        if (effect is EffectDef.ShuffleRedraw { Count: 0 } shuffle) return ShuffleTargetPolicy.WorthCasting(game, shuffle);
        if (effect is not EffectDef.ShuffleRedraw { Count: > 0 and var count, Who: null or Drawers.Each
                { Group: DamagedPlayers.Each }, From: not ShuffleSources.Graveyard } wheel) return true;

        var self = game.Self;
        var hand = self.Zones.Hand.Count - (card.Zone == ZoneType.Hand && card.Owner == self ? 1 : 0);

        // Only zone sizes enter this comparison. A wheel should gain cards, survive the next draw step,
        // and avoid refilling an opponent who has as much to gain as the caster.
        return hand <= Math.Min(3, count - 2) && self.Zones.Library.Count + wheel.CardsAdded(self, card) > count
            && (wheel.Who is null || game.AllPlayers.All(player => !player.IsInGame || player == self
                || self.Game?.AreOpponents(self.Id, player.Id) == false
                || player.Zones.Hand.Count >= Math.Max(4, hand + 2)));
    }
}
