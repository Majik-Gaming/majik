using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// Performs one instruction, then gives the named target's controller a targetless instruction.
    /// Use the controller of the original battlefield object, using last known information if that
    /// object left. Replacing the first instruction doesn't stop the rider (CR 608.2b, 608.2c, 608.2h).
    /// </summary>
    public sealed record ThenForTargetController(int Slot, EffectDef First, EffectDef Rider) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => First.EventAmountNeeds | Rider.EventAmountNeeds;

        internal override BotIntent Intent => First.Intent | Rider.Intent;
        internal override IEnumerable<LinkDef> Links => First.Links.Concat(Rider.Links);
        internal override string? SelfWords => First.SelfWords ?? Rider.SelfWords;
        internal override bool ReadsAnnouncedX => First.ReadsAnnouncedX || Rider.ReadsAnnouncedX;
        internal override bool ReadsCastSpellPower => First.ReadsCastSpellPower || Rider.ReadsCastSpellPower;
        internal override bool ContainsModalChoice => First.ContainsModalChoice || Rider.ContainsModalChoice;
        public override RecipientChange? DescribeRecipientChange() => First.DescribeRecipientChange();

        // The rider is the target's controller's, who is not known until a target is.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            First.CardsTakenFromLibrary(probe, player);

        public override bool TakesLife() => First.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            First.LifeChange(probe, player);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            First.SourceIn(writer) is { } first && Rider.SourceIn(writer) is { } rider
                ? $"new EffectDef.ThenForTargetController({DefinitionLiterals.Number(Slot)}, {first}, {rider})"
                : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Target(Slot) is not Permanent { Zone: ZoneType.Battlefield } target) return;

            var reference = target.Ref;
            var before = target.Controller;
            await First.Resolve(context).ConfigureAwait(false);
            var controller = target.Ref == reference && target.Zone == ZoneType.Battlefield
                ? target.Controller : target.Memory?.Of(reference)?.Controller ?? before;
            if (controller is not null) await Rider.Resolve(context.ForTargetlessPlayer(controller)).ConfigureAwait(false);
        }
    }
}
