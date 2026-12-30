using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class YourGraveyardDeparturesCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.YourGraveyardDepartures(Seq.Of(CardType.Creature)),
            new EffectDef.GainLife(QuantityDef.Of(1)),
            (game, _) =>
            {
                var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
                using var scope = game.Game.EnterScope();
                game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);
                return Task.CompletedTask;
            });
    }
}
