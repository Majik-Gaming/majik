using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The named player gains control of the affected permanents (CR 608.2b, 611.2a–b, 613.1b).</summary>
    public sealed record GainControl(Affected Who) : EffectDef, IChangesAGroup
    {
        public GainControl(int targetSlot) : this(new Affected.Target(targetSlot)) { }

        public Drawers Recipient { get; init; } = new Drawers.You();

        public DurationDef? Duration { get; init; }

        public bool NamesYou { get; init; }

        [DefinitionDerived("The target slot is part of the affected object.")]
        public int? TargetSlot => (Who as Affected.Target)?.Slot;

        internal override BotIntent Intent => Recipient is Drawers.You ? BotIntent.Removal : BotIntent.None;

        private bool EndsThisTurn => Duration == DurationDef.UntilEndOfTurn;

        internal override int? TargetPlayerSlot => (Recipient as Drawers.Target)?.Slot;

        internal override int? ChangedTargetSlot => TargetSlot;

        internal override EffectDef? AtJoinedTarget(int slot)
        {
            if (JoinedTargetSlot is not { } first) return null;
            var offset = slot - first;
            return this with
            {
                Who = Who is Affected.Target target ? target with { Slot = target.Slot + offset } : Who,
                Recipient = Recipient is Drawers.Target player ? player with { Slot = player.Slot + offset } : Recipient,
            };
        }

        internal override EffectDef? OfEarlierTarget(int slot) =>
            Who is Affected.Target target ? this with { Who = target with { Slot = slot } } : null;

        internal override EffectDef ChangeAbout(Affected who) => this with { Who = who };

        internal override Affected PermanentForFollowingStep() => Who;

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        public override int? DescribeBorrowedTarget() => EndsThisTurn && Recipient is Drawers.You ? TargetSlot : null;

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
            if (NamesYou) assignments = assignments.Length == 0 ? " { NamesYou = true }" : assignments[..^2] + ", NamesYou = true }";
            return effect + assignments;
        }

        internal override ValueTask Resolve(EffectContext context) => Change(context, Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(context, group);

        private ValueTask Change(EffectContext context, IReadOnlyList<object> group)
        {
            if (group.Count == 0) return ValueTask.CompletedTask;
            var toOwners = Recipient is Drawers.Each { Group: DamagedPlayers.Each };
            var trades = Who is Affected.ControlledByTarget { AlsoYou: true };
            var recipient = trades ? context.Target(Who.TargetSlot!.Value) as Players.Player
                : Recipient is Drawers.You ? context.Controller
                : !toOwners && Recipient.Resolve(context) is [var player] ? player : null;
            if (!toOwners && recipient is not { HasLost: false }) return ValueTask.CompletedTask;

            using var change = Affecting.ChangeTogether(group);
            using var batch = context.Controller.Game?.Services.Effects.TransferTogether(group.Count > 1);
            // CR 608.2h, 611.2c, 111.2. Resolve each object and its one recipient on the same board.
            foreach (var item in group)
            {
                if (Affecting.Permanent(item, Who) is not { ActiveEffects: { } effects } permanent) continue;
                var to = toOwners ? permanent.Owner : trades && permanent.Controller == recipient ? context.Controller : recipient;
                if (to is not { HasLost: false } beneficiary) continue;
                if (Duration is null)
                    effects.Register(ControlEffects.Gain(permanent, beneficiary), context.Resolution);
                else if (EndsThisTurn)
                    effects.Register(ControlEffects.GainUntilEndOfTurn(permanent, beneficiary), context.Resolution);
                else if (Duration is DurationDef.Conditional condition)
                    effects.Register(ControlEffects.GainWhile(permanent, beneficiary, context.CurrentSource, condition,
                        context.Controller), context.Resolution);
            }
            return ValueTask.CompletedTask;
        }
    }
}
