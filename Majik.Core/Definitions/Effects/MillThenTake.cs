using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>All these referents name the public objects moved by this instruction (CR 701.17c).</summary>
    public enum MilledName { Them, TheMilledCards, CardsMilledThisWay, ThoseCards }

    /// <summary>The printed condition for the next instruction (CR 118.12, 608.2c–d).</summary>
    public enum HandSelectionCondition { Always, IfDeclined, IfImpossible }

    /// <summary>Mill and choose from the public objects it moved (CR 608.2d, 701.17b–c).</summary>
    public sealed record MillThenTake(int Count, CostSpellFilter What) : EffectDef
    {
        public MilledName Called { get; init; }
        public bool SameSentence { get; init; }
        public bool Required { get; init; }
        public bool SaysReturn { get; init; }
        public CardNounStyle NounStyle { get; init; }
        public EffectDef? Then { get; init; }
        public HandSelectionCondition When { get; init; }

        internal override BotIntent Intent => BotIntent.CardAdvantage;
        internal override IEnumerable<EffectDef> InnerEffects => Present(Then);
        internal override IEnumerable<LinkDef> Links => Then?.Links ?? [];
        internal override TriggerOffer EventAmountNeeds => Then?.EventAmountNeeds ?? TriggerOffer.None;
        internal override bool ReadsAnnouncedX => Then?.ReadsAnnouncedX == true;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            (!probe.DrawsOnly && !player.HasLost && ReferenceEquals(probe.Controller, player)
                ? Math.Clamp(Count, 0, player.Zones.Library.Count) : 0)
            + (Then?.CardsTakenFromLibrary(probe, player) ?? 0);

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Then?.LifeChange(probe, player) is { } amount ? When == HandSelectionCondition.Always ? amount : Math.Min(0, amount) : 0;

        public override bool TakesLife() => Then?.TakesLife() == true;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (CardKindPhrase.SourceIn(What, writer) is not { } what) return null;
            var printed = new List<string>();
            if (Called != MilledName.Them) printed.Add($"Called = EffectDef.MilledName.{Called}");
            if (SameSentence) printed.Add("SameSentence = true");
            if (Required) printed.Add("Required = true");
            if (SaysReturn) printed.Add("SaysReturn = true");
            if (NounStyle != CardNounStyle.Shared)
                printed.Add(writer.Using("Majik.Core.CardText", $"NounStyle = CardNounStyle.{NounStyle}"));
            if (When != HandSelectionCondition.Always) printed.Add($"When = EffectDef.HandSelectionCondition.{When}");
            if (Then is not null)
            {
                if (Then.SourceIn(writer) is not { } then) return null;
                printed.Add($"Then = {then}");
            }
            var more = printed.Count == 0 ? "" : $" {{ {string.Join(", ", printed)} }}";
            return $"new EffectDef.MillThenTake({DefinitionLiterals.Number(Count)}, {what}){more}";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            if (player.HasLost) return;
            var result = await new Mill(new Drawers.You(), QuantityDef.Of(Count)).ResolveAction(context).ConfigureAwait(false);
            if (player.HasLost) return;

            var milled = result.Cards ?? [];
            var pick = await PublicHandSelection.ChooseOne(context, milled, What, optional: !Required,
                $"{context.SourceName}: {(SaysReturn ? "return a card to" : "put a card into")} your hand",
                counterInstead: When == HandSelectionCondition.IfDeclined && !context.SourceHasLeft ? context.Source as Permanent : null)
                .ConfigureAwait(false);
            if (player.HasLost) return;
            // CR 118.12: the branch tests the choice before any replacement of the chosen move.
            if (pick is not null)
                await ZoneService.MoveCardsOfAsync(player, [new ZoneMove(pick, ZoneType.Hand)], context.Resolution).ConfigureAwait(false);

            if (Then is not null && !player.HasLost && (When == HandSelectionCondition.Always || pick is null))
                await Then.Resolve(context).ConfigureAwait(false);
        }
    }
}
