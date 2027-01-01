using Majik.Core.CardText;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record Drawers
{
    /// <summary>The current or last known controller of the object named by the event (CR 608.2h).</summary>
    internal sealed record ObjectController(bool SaysThatCreature = false, bool SaysThatPermanent = false) : Drawers
    {
        private protected override IEnumerable<Player> Named(EffectContext context, IReadOnlyList<Player> seats) =>
            context.Resolution.TriggeringObjectController is { } player ? [player] : [];

        internal override string SourceIn(DefinitionSourceWriter writer) => SaysThatCreature
            ? "new Drawers.ObjectController(SaysThatCreature: true)"
            : SaysThatPermanent ? "new Drawers.ObjectController(SaysThatPermanent: true)" : "new Drawers.ObjectController()";
    }
}
