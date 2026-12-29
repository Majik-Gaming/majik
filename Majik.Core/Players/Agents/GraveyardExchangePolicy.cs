using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Compare creatures publicly ready to return with creatures the spell would sacrifice (CR 701.21).</summary>
internal static class GraveyardExchangePolicy
{
    internal static bool ImprovesPosition(SpellEmptinessProbe offer)
    {
        var advantage = 0;
        foreach (var player in offer.Ctx.AllPlayers)
        {
            if (!player.IsInGame) continue;
            var creaturesReturned = player.Zones.Graveyard.CardsView.Count(card =>
                CurrentCharacteristics.HasType(card, CardType.Creature));
            var creaturesLost = player.Zones.Battlefield.CardsView.Count(card =>
                card is Permanent { IsPresentOnBattlefield: true } && CurrentCharacteristics.HasType(card, CardType.Creature));
            var opponent = offer.Caster.Game?.AreOpponents(offer.Caster.Id, player.Id) ?? !ReferenceEquals(offer.Caster, player);
            advantage += opponent ? creaturesLost - creaturesReturned : creaturesReturned - creaturesLost;
        }
        return advantage > 0;
    }
}
