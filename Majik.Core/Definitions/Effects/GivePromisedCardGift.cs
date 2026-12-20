using Majik.Core.Cards;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    internal sealed record GivePromisedCardGift : EffectDef
    {
        internal override string TriggerKeyword => PermanentCardGiftDef.GiftKeyword;

        internal override async ValueTask Resolve(EffectContext context)
        {
            // CR 702.174e, 800.4a. The promised player is fixed, and may have left the game.
            if (context.Source is not Card source
                || source.PermanentGiftRecipientOn(context.Resolution.SourceObject) is not { } recipient
                || context.Controller.Game?.Players.FirstOrDefault(player => player.Id == recipient && player.IsInGame) is not { } player)
                return;
            await Fx.DrawCardsAsync(player, 1, context.Resolution).ConfigureAwait(false);
        }
    }
}
