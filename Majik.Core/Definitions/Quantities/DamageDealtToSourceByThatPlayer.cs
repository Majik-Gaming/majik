using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 120.3, 400.7, 608.2h. The damage dealt this turn to the source, as the object it was, by sources "that
    /// player" controlled as they dealt it: a number of its own for each player an instruction names.</summary>
    public sealed record DamageDealtToSourceByThatPlayer : QuantityDef
    {
        internal override int Evaluate(EffectContext context)
        {
            var player = context.ChosenPlayer
                ?? throw new InvalidOperationException("This damage is counted for each player of an instruction.");
            return context.Resolution.SourceObject is { } self
                ? player.Game?.Services.TurnState.DamageDealtToBy(self, player.Id) ?? 0
                : 0;
        }

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.DamageDealtToSourceByThatPlayer()";
    }
}
