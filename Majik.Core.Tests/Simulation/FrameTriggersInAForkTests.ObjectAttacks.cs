using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Targeting;
using Majik.TestSupport;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class ObjectAttacksCase : ForkCase
    {
        internal override Shape Shape => new(
            new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardType.Creature), TriggerPlayer.APlayer)
                { Against = TriggerDef.AttackedSide.Opponent },
            new EffectDef.LoseLife(LifeLosers.DefendingPlayer, QuantityDef.Of(1)),
            (game, _) =>
            {
                var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
                LiveAttack.Declare(game.Alice, game.Carol, attacker);
                return Evaluate(game, new CreatureAttacksEvent(attacker, game.Carol));
            });
    }
}
