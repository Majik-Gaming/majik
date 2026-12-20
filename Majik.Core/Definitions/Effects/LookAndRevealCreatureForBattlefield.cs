using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Look at the top cards, optionally reveal one eligible creature card and put it onto the
    /// battlefield, then randomize the unchosen cards onto the bottom (CR 701.20, 401.4, 608.2c).</summary>
    public sealed record LookAndRevealCreatureForBattlefield(int Count, QuantityDef MaximumManaValue) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Tutor;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            MaximumManaValue.SourceIn(writer) is { } cap
                ? $"new EffectDef.LookAndRevealCreatureForBattlefield({DefinitionLiterals.Number(Count)}, {cap})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            var cards = player.Zones.Library.CardsView.Take(Count).ToArray();
            if (cards.Length == 0) return;

            var cap = MaximumManaValue.Evaluate(context);
            var eligible = cards.Where(card => CurrentTypes.HasType(card, CardType.Creature) && SpellManaValue.Of(card) <= cap).ToArray();
            var resolution = context.Resolution;
            ICard? picked;
            using (RevealAndChoose.ShowLibraryCards(player, cards, context.SourceName, reveals: false))
            {
                var decisions = resolution.DecisionsOf(player);
                picked = decisions is null ? eligible.FirstOrDefault()
                    : await decisions.FromLookedAtAsync(player, resolution.Game, cards, eligible,
                        $"Reveal a creature card with mana value {cap} or less", resolution.Ct).ConfigureAwait(false);
            }

            if (picked is not null)
            {
                LibrarySearch.PublishRevealIfRequested(player, picked, context.SourceName);
                await ZoneService.PutOntoBattlefieldAsync(picked, player, resolution).ConfigureAwait(false);
            }
            LibraryBottom.PutInRandomOrder(player, cards.Where(card => !ReferenceEquals(card, picked)).ToArray());
        }
    }
}
