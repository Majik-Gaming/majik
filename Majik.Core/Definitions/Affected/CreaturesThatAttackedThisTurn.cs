using Majik.Core.CardText;
using Majik.Core.Cards;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>CR 400.7, 508.1, 508.4. Current creature objects declared as attackers in any combat this turn.</summary>
    public sealed record CreaturesThatAttackedThisTurn : Affected
    {
        internal override bool OnlyWhileACreature => true;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new Affected.CreaturesThatAttackedThisTurn()";

        internal override IReadOnlyList<object> Resolve(EffectContext context)
        {
            if ((context.Resolution.Game?.TurnNumber ?? context.Controller.Game?.TurnNumber) is not { } turn) return [];
            return [.. context.PermanentScope.Players
                .SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
                .Where(creature => creature.AttackedOnTurn(turn) && creature.IsEffectivelyCreature())];
        }
    }
}
