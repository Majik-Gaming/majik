using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Keywords;

using Majik.Core.Cards;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Scry 2", "surveil 1" (CR 701.22, 701.25): the ability's controller looks at that many cards from the top
    /// of their own library, through the one path that replaces the instruction before anybody looks and tells only that
    /// player the cards (CR 401.2). The count is fixed as the instruction resolves (CR 608.2h).</summary>
    public sealed record LibraryLook : EffectDef
    {
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            trigger.Watches(Operation == LibraryOperation.Scry ? KeywordActionFamilies.Scry : KeywordActionFamilies.Surveil);

        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);

        // One more card to look at breaks a tie between two looks.
        internal override double ModeWorth(Players.Agents.ModeJudge.View view) =>
            Count is QuantityDef.Fixed looked ? view.Unread + 0.05 * looked.Value : base.ModeWorth(view);

        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer;

        public LibraryLook(LibraryOperation Operation, QuantityDef Count)
        {
            this.Operation = Operation is LibraryOperation.Scry or LibraryOperation.Surveil
                ? Operation
                : throw new ArgumentOutOfRangeException(nameof(Operation), Operation, "Scry or surveil.");
            this.Count = Count ?? throw new ArgumentNullException(nameof(Count));
        }

        public LibraryOperation Operation { get; }

        public QuantityDef Count { get; }

        internal bool SaysYou { get; init; }

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        internal override int? ResolutionSacrificeValue(EffectContext context, Permanent fodder) =>
            Math.Min(Count.Evaluate(context), context.Controller.Zones.Library.Count);

        // CR 603.5: "you may surveil 1". Asked before anybody looks.
        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Count is QuantityDef.Fixed { Value: var count }
                ? $"{(Operation == LibraryOperation.Scry ? "scry" : "surveil")} {count}" : null;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Count.SourceIn(writer) is not { } count ? null
                : writer.Using("Majik.Core.Effects", $"new EffectDef.LibraryLook(LibraryOperation.{Operation}, {count})"
                    + (SaysYou ? " { SaysYou = true }" : ""));

        internal override ValueTask Resolve(EffectContext context)
        {
            var count = Count.Evaluate(context);
            return Operation == LibraryOperation.Scry
                ? ScryAction.RunAsync(context.Controller, count, context.Resolution)
                : SurveilAction.RunAsync(context.Controller, count, context.Resolution);
        }
    }
}
