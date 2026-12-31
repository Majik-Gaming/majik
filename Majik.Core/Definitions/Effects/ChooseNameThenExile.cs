using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Name a card, then search the targeted opponent's graveyard, hand and library for that name.
    /// Exile the chosen cards together. They shuffle and the following instruction may read which cards
    /// actually went from their hand to exile (CR 201.3, 608.2c, 614.6, 701.23a–b, 701.24a).</summary>
    public sealed record ChooseNameThenExile(int Slot, int? AtMost, EffectDef? Then = null) : EffectDef
    {
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Then?.CausesWatchedAction(trigger) == true;

        internal override BotIntent Intent => BotIntent.HandHate;
        internal override TriggerOffer EventAmountNeeds => Then?.EventAmountNeeds ?? TriggerOffer.None;

        public override bool TakesLife() => Then?.TakesLife() == true;

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Then?.LifeChange(Supposing(probe), player) ?? 0;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Then?.CardsTakenFromLibrary(Supposing(probe), player) ?? 0;

        // The name and picks are made on resolution. The hand size is a public upper bound on the follow-up.
        private LibraryTakeProbe Supposing(LibraryTakeProbe probe) => probe.Targeted is [{ HasLost: false } target, ..]
            ? probe with { ExpectedHandExiles = Math.Min(target.Zones.Hand.Count, AtMost ?? int.MaxValue) }
            : probe;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var then = Then?.SourceIn(writer);
            return Then is not null && then is null ? null
                : $"new EffectDef.ChooseNameThenExile({DefinitionLiterals.Number(Slot)}, "
                  + $"{(AtMost is { } cap ? DefinitionLiterals.Number(cap) : "null")}{(then is null ? "" : $", {then}")})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Target(Slot) is not Player { HasLost: false } target) return;
            var resolution = context.Resolution;
            var chooser = context.Controller;
            var name = await CardNameChoice.AskAsync(resolution, chooser, nonlandOnly: false, context.SourceName, target)
                .ConfigureAwait(false);
            if (name is null || target.HasLost || chooser.HasLost) return;
            var zones = ResolvingGame.Zones(resolution, null) ?? chooser.Game?.Services.Zones;
            if (zones is null) return;

            var limit = chooser.Game?.Services.Effects.LibrarySearchLimit(chooser) ?? int.MaxValue;
            IReadOnlyList<ICard> shown = [.. target.Zones.Graveyard.CardsView, .. target.Zones.Hand.CardsView,
                .. target.Zones.Library.CardsView.Take(limit)];
            var candidates = shown.OfType<Card>().Where(card => CardNames.Has(card, name)).Cast<ICard>().ToList();
            var objects = candidates.ToDictionary(card => card, card => ((Card)card).Ref);
            var moves = new List<ZoneMove>();
            // Even with no matches the searcher can see the zones they are entitled to search (CR 701.23a–b).
            while (moves.Count < (AtMost ?? int.MaxValue) && (moves.Count == 0 || candidates.Count > 0))
            {
                var pick = await LibrarySearch.PromptOnlyAsync(resolution, chooser, candidates,
                    AtMost is { } most ? $"{name} to exile ({moves.Count + 1} of up to {most})" : $"{name} to exile",
                    revealReason: null, shown, searchesLibrary: limit > 0, mayDecline: true, qualified: true)
                    .ConfigureAwait(false);
                if (target.HasLost || chooser.HasLost) return;
                if (pick is null || !candidates.Remove(pick)) break;
                moves.Add(new ZoneMove(pick, ZoneType.Exile) { ExpectedObject = objects[pick] });
            }

            var exiled = await zones.MoveCardsReportingAsync(moves, resolution).ConfigureAwait(false);
            if (target.HasLost) return;
            LibraryShuffle.ShuffleLibrary(target, $"search:{context.SourceName}");
            if (Then is not null)
            {
                var fromHand = exiled.Count(move => move is { From: ZoneType.Hand, To: ZoneType.Exile, Result: not null });
                await Then.Resolve(context.WithExiledFromHand(fromHand)).ConfigureAwait(false);
            }
        }
    }
}
