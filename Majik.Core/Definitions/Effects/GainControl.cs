using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Gain control of one still-legal target for the stated duration (CR 608.2b, 611.2a-b, 613.1b).</summary>
    public sealed record GainControl(Affected Who) : EffectDef, IChangesAGroup
    {
        public GainControl(int targetSlot) : this(new Affected.Target(targetSlot)) { }

        public Drawers Recipient { get; init; } = new Drawers.You();

        public DurationDef? Duration { get; init; }

        [DefinitionDerived("The target slot is part of the affected object.")]
        public int? TargetSlot => JoinedTargetSlot;

        internal override BotIntent Intent => BotIntent.Removal;

        private bool EndsThisTurn => Duration == DurationDef.UntilEndOfTurn;

        internal override int? JoinedTargetSlot => (Who as Affected.Target)?.Slot;

        internal override int? ChangedTargetSlot => JoinedTargetSlot;

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Who is Affected.Target target ? this with { Who = target with { Slot = slot } } : null;

        internal override EffectDef? OfEarlierTarget(int slot) => AtJoinedTarget(slot);

        internal override EffectDef ChangeAbout(Affected who) => this with { Who = who };

        internal override Affected PermanentForFollowingStep() => Who;

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        public override int? DescribeBorrowedTarget() => EndsThisTurn && Recipient is Drawers.You ? JoinedTargetSlot : null;

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who.AskedAbout(targets) is { } subject ? "gain control of " + subject : null;

        internal override string? SelfWords => Who.SelfWords ?? (Duration as DurationDef.Conditional)?.SourceWords;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var who = Who is Affected.Target { Distributive: false, JoinedSource: null, NoEach: false } target
                ? DefinitionLiterals.Number(target.Slot) : Who.SourceIn(writer);
            if (who is null) return null;
            var effect = $"new EffectDef.GainControl({who})";
            var duration = Duration is null ? null : writer.Duration(Duration);
            if (Duration is not null && duration is null) return null;
            var recipient = Recipient is Drawers.You ? null : Recipient.SourceIn(writer);
            if (Recipient is not Drawers.You && recipient is null) return null;
            var assignments = (duration, recipient) switch
            {
                (null, null) => "",
                (null, _) => $" {{ Recipient = {recipient} }}",
                (_, null) => $" {{ Duration = {duration} }}",
                _ => $" {{ Duration = {duration}, Recipient = {recipient} }}",
            };
            return effect + assignments;
        }

        internal override ValueTask Resolve(EffectContext context) => Change(context, Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(context, group);

        private ValueTask Change(EffectContext context, IReadOnlyList<object> group)
        {
            if (group.Count == 0) return ValueTask.CompletedTask;
            var recipient = Recipient is Drawers.You ? context.Controller
                : Recipient.Resolve(context) is [var player] ? player : null;
            if (recipient is null || recipient.HasLost) return ValueTask.CompletedTask;

            using var change = Affecting.ChangeTogether(group);
            foreach (var item in group)
            {
                if (Affecting.Permanent(item, Who) is not { ActiveEffects: { } effects } permanent) continue;
                if (Duration is null)
                    effects.Register(ControlEffects.Gain(permanent, recipient), context.Resolution);
                else if (EndsThisTurn)
                    effects.Register(ControlEffects.GainUntilEndOfTurn(permanent, recipient), context.Resolution);
                else if (Duration is DurationDef.Conditional condition)
                    effects.Register(ControlEffects.GainWhile(permanent, recipient, context.CurrentSource, condition,
                        context.Controller), context.Resolution);
            }
            return ValueTask.CompletedTask;
        }
    }
}
