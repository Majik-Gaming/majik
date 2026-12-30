using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 608.2b, 707.12. Exile the target, make a copy of that card, and offer to cast it during resolution.</summary>
    [CastsWhileResolving]
    public sealed record ExileThenCastCopy(int TargetSlot) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.ExileThenCastCopy({DefinitionLiterals.Number(TargetSlot)})";

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Target(TargetSlot) is not Card { Zone: ZoneType.Graveyard } card) return;
            if (ResolvingGame.Zones(context.Resolution, null) is not { } zones) return;
            await zones.MoveCardToAsync(card, ZoneType.Exile, context.Resolution).ConfigureAwait(false);
            if (card.Zone == ZoneType.Exile)
                await CardCopies.MayCastCopyAsync(context.Resolution, context.Controller, card).ConfigureAwait(false);
        }
    }
}
