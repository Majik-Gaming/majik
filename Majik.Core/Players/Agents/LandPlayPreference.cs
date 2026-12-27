using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

public static class LandPlayPreference
{
    /// <summary>The shared land candidate, including a modal land played from a standing permission (CR 305, 712.12).</summary>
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

    /// <summary>Use expiring permissions first, then clear the known library top or keep a land in hand for later.</summary>
    public static (int Deadline, int Zone) Order(ICard land) => (ExilePlayPermission.PlayPriority(land), land.Zone switch
    {
        ZoneType.Library => 0,
        ZoneType.Graveyard => 1,
        ZoneType.Hand => 2,
        _ => 3,
    });
}
