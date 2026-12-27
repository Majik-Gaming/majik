using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Exile a target player's graveyard as one event, then use only the cards that actually moved to exile
    /// (CR 400.7, 608.2b–h, 614.6, 701.13a). The result belongs to this resolution alone.</summary>
    public sealed record ExileGraveyard(int TargetSlot, EffectDef Then) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Removal | Then.Intent;
        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds;
        internal override IEnumerable<LinkDef> Links => Then.Links;
        internal override string? SelfWords => Then.SelfWords;
        internal override bool ReadsAnnouncedX => Then.ReadsAnnouncedX;
        internal override bool ReadsCastSpellPower => Then.ReadsCastSpellPower;
        internal override bool ContainsModalChoice => Then.ContainsModalChoice;
        internal override bool HasChapterGame => GraveyardExileCountFamily.Reads(this);
        public override bool DrawsAnnouncedX() => Then.DrawsAnnouncedX();
        public override bool TakesLife() => Then.TakesLife();
        public override int LifeChange(LibraryTakeProbe probe, Player player) => Then.LifeChange(Supposing(probe), player);
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Then.CardsTakenFromLibrary(Supposing(probe), player);

        // The follow-up is judged as if every card now in the targeted graveyard were exiled (CR 608.2h).
        private static LibraryTakeProbe Supposing(LibraryTakeProbe probe) => probe.Targeted is [{ IsInGame: true } target, ..]
            ? probe with
            {
                ExiledGraveyardTypes = target.Zones.Graveyard.CardsView.Where(IsCard)
                    .Select(card => CardTypeRules.Mask(CurrentCharacteristics.Types(card))).ToArray(),
            }
            : probe;

        // CR 111.6: a token is no card.
        private static bool IsCard(ICard card) => card is not Permanent { IsToken: true };

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Then.SourceIn(writer) is { } then
                ? $"new EffectDef.ExileGraveyard({DefinitionLiterals.Number(TargetSlot)}, {then})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Target(TargetSlot) is not Player { IsInGame: true } target) return;
            var graveyard = target.Zones.Graveyard.CardsView;
            if (graveyard.Count == 0)
            {
                await Then.Resolve(context.WithExiledGraveyard(default)).ConfigureAwait(false);
                return;
            }

            var moves = new List<ZoneMove>(graveyard.Count);
            var typesByObject = new Dictionary<ObjectRef, uint>(graveyard.Count);
            foreach (var item in graveyard)
            {
                if (item is not Card card) continue;
                moves.Add(new ZoneMove(card, ZoneType.Exile) { ExpectedObject = card.Ref });
                if (IsCard(card))
                    typesByObject.Add(card.Ref, CardTypeRules.Mask(CurrentCharacteristics.Types(card)));
            }

            var committed = await target.Game!.Services.Zones.MoveCardsReportingAsync(moves, context.Resolution)
                .ConfigureAwait(false);
            var exiledTypes = new uint[committed.Count];
            var count = 0;
            foreach (var move in committed)
                if (move is { From: ZoneType.Graveyard, To: ZoneType.Exile }
                    && typesByObject.TryGetValue(move.Original, out var types))
                    exiledTypes[count++] = types;

            // The report describes the commit, even if another event or the commander SBA moves the card again (CR 903.9a).
            await Then.Resolve(context.WithExiledGraveyard(exiledTypes.AsMemory(0, count))).ConfigureAwait(false);
        }
    }
}
