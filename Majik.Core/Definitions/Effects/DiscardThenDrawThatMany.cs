using Majik.Core.Players;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Discard any number of cards, then draw that many cards" (CR 608.2c, 701.9a): the controller chooses
    /// cards from their hand one at a time, or none, they are discarded together, and as many are drawn as were really
    /// discarded, wherever they went.</summary>
    public sealed record DiscardThenDrawThatMany : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override bool HasChapterGame => true;

        // The hand it discards is the one left once the spell has been cast (CR 601.2a).
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            ReferenceEquals(player, probe.Controller)
                ? player.Zones.Hand.GetCards().Count(card => !ReferenceEquals(card, probe.Source)) : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.DiscardThenDrawThatMany()";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var held = context.Controller.Zones.Hand.GetCards().Count();
            var discarded = await DiscardChoice.DiscardAsync(context.Resolution, context.Controller, new DiscardRule(held)
            {
                UpTo = true,
                Redraws = true,
                Prompt = "Choose a card to discard, or none to stop",
            }).ConfigureAwait(false);
            if (discarded.Count > 0)
                await Fx.DrawCardsAsync(context.Controller, discarded.Count, context.Resolution).ConfigureAwait(false);
        }
    }
}
