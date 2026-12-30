using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

public static class LandPlayPreference
{
    /// <summary>The shared land candidate, including a modal land played from a standing permission (CR 305, 712.9).</summary>
    public static ICard? CardIn(PriorityAction action) => action switch
    {
        PriorityAction.PlayLand land => land.Land,
        PriorityAction.CastSpell
        {
            MdfcBackFace: true,
            Card: Card { Zone: ZoneType.Library or ZoneType.Graveyard, MdfcState.CastableBackFace.IsLand: true }
        } face => face.Card,
        _ => null,
    };

    /// <summary>False for a land that is sacrificed as it arrives unless a price is paid, when its player cannot pay it now
    /// (CR 118.12a). It stays in hand for a later turn.</summary>
    internal static bool Survives(ICard land, Player player)
    {
        var abilities = land.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is TriggeredAbility
                {
                    Definition:
                    {
                        When: TriggerDef.EntersSelf, If: null,
                        Effect: EffectDef.MayPay { Who: null, Otherwise: EffectDef.SacrificeSource, Price: CostDef.Mana price },
                    },
                } && new ManaAvailability(PaymentContext.For(player)).CanPayWithAnySource(ManaCost.Parse(price.Cost),
                    ManaSpendContext.None) == ManaAffordability.Impossible)
                return false;
        return true;
    }

    /// <summary>False for a land in hand that keeps a creature alive there: one whose size counts the hand would die as the
    /// land is played (CR 704.5f-g).</summary>
    internal static bool SparesCreatures(ICard land, Player player) => !EntrySizePolicy.EndsACreature(land, player);

    /// <summary>Use expiring permissions first, then clear the known library top or keep a land in hand for later.</summary>
    public static (int Deadline, int Zone) Order(ICard land) => (ExilePlayPermission.PlayPriority(land), land.Zone switch
    {
        ZoneType.Library => 0,
        ZoneType.Graveyard => 1,
        ZoneType.Hand => 2,
        _ => 3,
    });
}
