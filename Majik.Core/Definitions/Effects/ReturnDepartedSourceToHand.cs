using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Return the card that the source became when it left for a graveyard (CR 400.3, 400.7e, 603.6c).</summary>
    public sealed record ReturnDepartedSourceToHand : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.ReturnDepartedSourceToHand()";

        internal override ValueTask Resolve(EffectContext context)
        {
            var rc = context.Resolution;
            if (context.DepartedSourceInGraveyard() is not { Owner: { } owner } card)
                return ValueTask.CompletedTask;

            var zones = ResolvingGame.Zones(rc, null) ?? owner.Game?.Services.Zones;
            return zones?.MoveCardAsync(card, ZoneType.Graveyard, ZoneType.Hand, rc) ?? ValueTask.CompletedTask;
        }
    }
}
