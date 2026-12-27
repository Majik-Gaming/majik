using Majik.Core.CardText.Families;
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
        internal override TriggerOffer EventAmountNeeds => MaximumManaValue.EventAmountOffer;

        internal override BotIntent Intent => BotIntent.Tutor;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            MaximumManaValue.SourceIn(writer) is { } cap
                ? $"new EffectDef.LookAndRevealCreatureForBattlefield({DefinitionLiterals.Number(Count)}, {cap})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            var cards = player.Zones.Library.CardsView.Take(Count).ToArray();
            if (cards.Length == 0) return;

            using var looking = RevealAndChoose.ShowLibraryCards(player, cards, context.SourceName, reveals: false);
            var cap = MaximumManaValue.Evaluate(context);
            var eligible = cards.Where(card => CurrentCharacteristics.HasType(card, CardType.Creature) && SpellManaValue.Of(card) <= cap).ToArray();
            var picked = await ChooseLookedAtLibraryCard(context, cards, eligible,
                $"Reveal a creature card with mana value {cap} or less").ConfigureAwait(false);

            if (picked is not null && looking.Shows(picked))
            {
                LibrarySearch.PublishRevealIfRequested(player, picked, context.SourceName);
                if (looking.Shows(picked))
                    await ZoneService.PutOntoBattlefieldAsync(picked, player, context.Resolution).ConfigureAwait(false);
            }
            LibraryBottom.PutInRandomOrder(player, cards.Where(card => !ReferenceEquals(card, picked)), looking);
        }
    }

    private static async ValueTask<ICard?> ChooseLookedAtLibraryCard(
        EffectContext context, IReadOnlyList<ICard> cards, IReadOnlyList<ICard> eligible, string label, bool mayDecline = true,
        LibraryDistributionPick? distribution = null)
    {
        var player = context.Controller;
        var resolution = context.Resolution;
        var decisions = resolution.DecisionsOf(player);
        return decisions is null ? eligible.FirstOrDefault()
            : await decisions.FromLookedAtAsync(player, resolution.Game, cards, eligible, label, casting: null,
                resolution.Ct, mayDecline, distribution)
                .ConfigureAwait(false);
    }
}
