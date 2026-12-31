using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Exile a targeted graveyard card, then choose the instruction by its type as it was in the graveyard
    /// (CR 400.7, 608.2b, 608.2h, 701.13a). Without "Otherwise" a card of another type brings nothing.</summary>
    internal sealed record ExileTargetThenByType(int Slot, CardType Type, EffectDef IfType, EffectDef? Otherwise = null) : EffectDef
    {
        // What it does to its target. The branches are for the controller: their intent would point the target choice at
        // the bot's own graveyard.
        internal override BotIntent Intent => BotIntent.Removal;
        internal override TriggerOffer EventAmountNeeds => IfType.EventAmountNeeds | (Otherwise?.EventAmountNeeds ?? default);
        internal override IEnumerable<LinkDef> Links => IfType.Links.Concat(Otherwise?.Links ?? []);
        internal override string? SelfWords => Otherwise?.SelfWords ?? IfType.SelfWords;
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            IfType.CausesWatchedAction(trigger) || Otherwise?.CausesWatchedAction(trigger) == true;

        internal override bool ContainsModalChoice => IfType.ContainsModalChoice || Otherwise?.ContainsModalChoice == true;
        public override bool TakesLife() => IfType.TakesLife() || Otherwise?.TakesLife() == true;
        public override bool DrawsAnnouncedX() => IfType.DrawsAnnouncedX() || Otherwise?.DrawsAnnouncedX() == true;
        internal override bool ReadsAnnouncedX => IfType.ReadsAnnouncedX || Otherwise?.ReadsAnnouncedX == true;
        internal override bool ReadsCastSpellPower => IfType.ReadsCastSpellPower || Otherwise?.ReadsCastSpellPower == true;

        // Without a graveyard-card target in the probe, either branch may apply.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Math.Max(IfType.CardsTakenFromLibrary(probe, player), Otherwise?.CardsTakenFromLibrary(probe, player) ?? 0);

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(IfType.LifeChange(probe, player), Otherwise?.LifeChange(probe, player) ?? 0);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (IfType.SourceIn(writer) is not { } yes) return null;
            string? no = null;
            if (Otherwise is not null && (no = Otherwise.SourceIn(writer)) is null) return null;
            var otherwise = no is null ? "" : $", {no}";
            return writer.Using("Majik.Core.Cards.Types",
                $"new EffectDef.ExileTargetThenByType({DefinitionLiterals.Number(Slot)}, CardType.{Type}, {yes}{otherwise})");
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Target(Slot) is not ICard { Zone: ZoneType.Graveyard } card) return;
            var next = CurrentCharacteristics.HasType(card, Type) ? IfType : Otherwise;
            await Fx.MoveToExileAsync(card, context.Resolution).ConfigureAwait(false);
            if (next is not null) await next.Resolve(context).ConfigureAwait(false);
        }
    }
}
