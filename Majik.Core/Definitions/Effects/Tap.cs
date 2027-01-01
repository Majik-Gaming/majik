using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.26a. Tap the objects named by the instruction.</summary>
    public sealed record Tap(Affected Who) : EffectDef
    {
        /// <summary>The preceding condition names the Aura's creature as "it".</summary>
        public bool NamesHostAsIt { get; init; }

        internal override int? JoinedTargetSlot => (Who as Affected.Target)?.Slot;

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Who is Affected.Target target ? this with { Who = target with { Slot = slot } } : null;

        internal override BotIntent Intent => BotIntent.Removal;

        internal override bool HasInstructionValue => Who is Affected.AttachedHost;

        internal override AttachedHostActionWorth.Action? HostAction =>
            HasInstructionValue ? AttachedHostActionWorth.Action.Tap : null;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            HasInstructionValue ? AttachedHostActionWorth.For(game, source, AttachedHostActionWorth.Action.Tap, givesUp) : 0;

        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: false, Temporary: true, LeavesTapped: true);

        public override CastMoment? DescribeCastMoment() => new(CastNeed.OpposingUntapped, Who);
        internal override double ModeWorth(Players.Agents.ModeJudge.View view) =>
            Players.Agents.GroupTapPolicy.IsGroup(this) ? view.GroupTap(this) : base.ModeWorth(view);
        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override string? SelfWords => Who.SelfWords;

        internal override Affected PermanentForFollowingStep() => Who;

        internal override string PermanentStepWords(string subject, bool continues) => "tap " + subject;

        internal override void ProjectBoundStep(ref Players.Agents.BoundStepWorth worth) => worth.Tap();

        // CR 603.5: "you may" is asked as the ability resolves.
        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.ThisObject self ? "tap " + (self.PrintedReference ?? "this permanent")
                : Who is Affected.Target && targets is [var target] ? "tap " + target.Description : null;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who
                ? $"new EffectDef.Tap({who})" + (NamesHostAsIt ? " { NamesHostAsIt = true }" : "") : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            Fx.TapTogether(Who.Resolve(context), context.Controller);
            return ValueTask.CompletedTask;
        }
    }
}
