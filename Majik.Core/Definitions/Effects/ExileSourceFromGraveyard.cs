using Majik.Core.Cards;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Exile the resolving ability's own graveyard object (CR 400.7, 701.13a).</summary>
    internal sealed record ExileSourceFromGraveyard : EffectDef
    {
        internal override string SourceIn(CardText.DefinitionSourceWriter writer) => "new EffectDef.ExileSourceFromGraveyard()";

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.SourceCard is not { Zone: ZoneType.Graveyard, Owner: { } owner } card
                || !TrackedObject.StillNames(card, context.Resolution.SourceObject ?? card.Ref))
                return ValueTask.CompletedTask;
            return ZoneService.MoveCardsOfAsync(owner, [new ZoneMove(card, ZoneType.Exile)], context.Resolution);
        }
    }
}
