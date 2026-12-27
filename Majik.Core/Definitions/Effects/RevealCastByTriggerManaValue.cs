using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 202.3e, 608.2g, 701.20. Reveal the firing's mana value in cards, offer one bounded free spell,
    /// then send the remaining original library objects to the bottom in random order.</summary>
    [CastsWhileResolving]
    public sealed record RevealCastByTriggerManaValue : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CardAdvantage;
        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.RevealCastByTriggerManaValue()";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var resolution = context.Resolution;
            if (you.HasLost || resolution.TriggeringAmount is not { } limit || limit <= 0) return;

            var revealed = you.Zones.Library.CardsView.Take(limit).ToArray();
            if (revealed.Length == 0) return;

            using var showing = RevealAndChoose.ShowLibraryCards(you, revealed, context.SourceName, reveals: true);
            await new ResolvingCastOffer(you, EffectCast.WithoutPayingUpTo(limit))
                .FromLibraryAsync(resolution, revealed, showing, revealed: true).ConfigureAwait(false);

            LibraryBottom.PutInRandomOrder(you, revealed, showing);
        }
    }
}
