using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.Core.Events;

namespace Majik.Core.Definitions;

/// <summary>CR 608.2h. Facts of the card as revealed in its library, even if that object later leaves.
/// <paramref name="PlayerId"/> is the player who revealed it, who owns every card there (CR 400.3).</summary>
internal readonly record struct RevealedTopCard(
    ObjectRef Object, Guid PlayerId, bool IsLand, bool IsCreature, int ManaValue);

public abstract partial record EffectDef
{
    /// <summary>CR 101.4, 701.20, 800.4a. Each player still in the game reveals their top card at once.
    /// The following instructions may read the revealed cards as they were in the library (CR 608.2h).</summary>
    public sealed record RevealTopBatch(EffectDef Then) : EffectDef
    {
        internal const string Words = "Each player reveals the top card of their library";

        // The outer row reads its joins and every following instruction before binding this clause.
        internal static RevealTopBatch? Read(ReadOnlySpan<char> words, EffectDef then) =>
            words.Equals(Words, StringComparison.OrdinalIgnoreCase) ? new(then) : null;

        internal override IEnumerable<LinkDef> Links => Then.Links;
        internal override Cards.BotIntent Intent => Then.Intent;
        internal override string? SelfWords => Then.SelfWords;
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Then.CausesWatchedAction(trigger);

        internal override bool ContainsModalChoice => Then.ContainsModalChoice;
        internal override bool ReadsAnnouncedX => Then.ReadsAnnouncedX;
        internal override bool ReadsCastSpellPower => Then.ReadsCastSpellPower;
        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds;
        public override bool DrawsAnnouncedX() => Then.DrawsAnnouncedX();
        public override bool TakesLife() => Then.TakesLife();

        // A preview can see the draw instruction, but does not evaluate the reveal.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Then.CardsTakenFromLibrary(probe, player);

        public override int LifeChange(LibraryTakeProbe probe, Player player) => Then.LifeChange(probe, player);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Then.SourceIn(writer) is { } then ? $"new EffectDef.RevealTopBatch({then})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var players = resolution.Game is { } game
                ? ApnapOrdering.Players(game)
                : ApnapOrdering.PlayersThisTurn([.. context.Scope.Players]);
            List<Card>? cards = null;
            ImmutableArray<RevealedTopCard>.Builder? facts = null;
            foreach (var player in players)
            {
                var library = player.Zones.Library.CardsView;
                if (!player.IsInGame || library.Count == 0 || library[0] is not Card top) continue;
                (cards ??= new(players.Count)).Add(top);
                (facts ??= ImmutableArray.CreateBuilder<RevealedTopCard>(players.Count)).Add(new(
                    top.Ref, player.Id,
                    CurrentCharacteristics.HasType(top, CardType.Land),
                    CurrentCharacteristics.HasType(top, CardType.Creature),
                    SpellManaValue.With(top, x: 0)));
            }

            if (cards is null)
            {
                await Then.Resolve(context.WithRevealedTopCards([])).ConfigureAwait(false);
                return;
            }

            var result = facts!.ToImmutable();
            // Grant sight to the whole batch before its first notification. A move or shuffle
            // revokes sight on that object (CR 400.7, 701.20d–e); the frozen facts remain.
            using var showing = HiddenZoneReveals.Show(cards, ZoneType.Library,
                resolving: ResolvingGame.Stack(resolution, null)?.CurrentlyResolvingEntryId);
            var bus = ResolvingGame.EventBus(resolution, null);
            var reason = context.SourceName is { Length: > 0 } name ? name : "Reveal";
            foreach (var card in cards)
                bus?.Publish(new CardRevealedEvent(card, card.Owner!, ZoneType.Library, reason));

            await Then.Resolve(context.WithRevealedTopCards(result)).ConfigureAwait(false);
        }
    }
}
