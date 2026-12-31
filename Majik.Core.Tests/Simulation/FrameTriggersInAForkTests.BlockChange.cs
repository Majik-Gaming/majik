using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class BlockChangeCase : ForkCase
    {
        internal override Shape Shape => new(
            new TriggerDef.BlockChange(TriggerDef.BlockEventKind.BecomesBlocked, ObjectFilter.Is(CardType.Creature))
            {
                PrintedReference = "this creature",
                Opposite = ObjectFilter.Is(CardType.Creature),
                PerPair = true,
            },
            PumpNamedCreature(),
            (game, bearer) => Evaluate(game, new BlockChangeEvent(TriggerDef.BlockEventKind.BecomesBlocked,
                bearer, opposite: (Permanent)game.Place(game.Bob, "Grizzly Bears"))));
    }
}
