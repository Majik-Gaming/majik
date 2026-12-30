using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class ControlStateCase : ForkCase
    {
        internal override Shape Shape => new(
            new TriggerDef.ControlState(new ConditionDef.YouControlNone(ObjectFilter.Is(CardSubtype.Island))),
            new EffectDef.SacrificeSource(new Affected.ThisObject("this creature")),
            async (game, bearer) => await game.EnterAsync(game.Alice, bearer), Placed: false);
    }
}
