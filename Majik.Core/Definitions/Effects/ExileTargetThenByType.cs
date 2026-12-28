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
    /// (CR 400.7, 608.2b, 608.2h, 701.13a).</summary>
    internal sealed record ExileTargetThenByType(int Slot, CardType Type, EffectDef IfType, EffectDef Otherwise) : EffectDef
    {
        // What it does to its target. The branches are for the controller: their intent would point the target choice at
        // the bot's own graveyard.
        internal override BotIntent Intent => BotIntent.Removal;
        internal override TriggerOffer EventAmountNeeds => IfType.EventAmountNeeds | Otherwise.EventAmountNeeds;
        internal override IEnumerable<LinkDef> Links => IfType.Links.Concat(Otherwise.Links);
        internal override string? SelfWords => Otherwise.SelfWords ?? IfType.SelfWords;
        internal override bool ContainsModalChoice => IfType.ContainsModalChoice || Otherwise.ContainsModalChoice;
        public override bool TakesLife() => IfType.TakesLife() || Otherwise.TakesLife();
        public override bool DrawsAnnouncedX() => IfType.DrawsAnnouncedX() || Otherwise.DrawsAnnouncedX();
        internal override bool ReadsAnnouncedX => IfType.ReadsAnnouncedX || Otherwise.ReadsAnnouncedX;
        internal override bool ReadsCastSpellPower => IfType.ReadsCastSpellPower || Otherwise.ReadsCastSpellPower;

        // Without a graveyard-card target in the probe, either branch may apply.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Math.Max(IfType.CardsTakenFromLibrary(probe, player), Otherwise.CardsTakenFromLibrary(probe, player));

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(IfType.LifeChange(probe, player), Otherwise.LifeChange(probe, player));

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            IfType.SourceIn(writer) is { } yes && Otherwise.SourceIn(writer) is { } no
                ? writer.Using("Majik.Core.Cards.Types",
                    $"new EffectDef.ExileTargetThenByType({DefinitionLiterals.Number(Slot)}, CardType.{Type}, {yes}, {no})")
                : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Target(Slot) is not ICard { Zone: ZoneType.Graveyard } card) return;
            var next = CurrentCharacteristics.HasType(card, Type) ? IfType : Otherwise;
            await Fx.MoveToExileAsync(card, context.Resolution).ConfigureAwait(false);
            await next.Resolve(context).ConfigureAwait(false);
        }
    }
}
