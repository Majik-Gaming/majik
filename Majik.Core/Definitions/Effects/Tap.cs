using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.26a. Tap the objects named by the instruction.</summary>
    public sealed record Tap(Affected Who) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Removal;

        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: false, Temporary: true, LeavesTapped: true);

        public override CastMoment? DescribeCastMoment() => new(CastNeed.OpposingUntapped, Who);
        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override string? SelfWords => Who.SelfWords;

        // CR 603.5: "you may" is asked as the ability resolves.
        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.Target && targets is [var target] ? "tap " + target.Description : null;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.Tap({who})" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var group = Who.Resolve(context);
            using var change = Affecting.ChangeTogether(group);
            foreach (var permanent in group.OfType<Permanent>())
                Fx.Tap(permanent, context.Controller);
            return ValueTask.CompletedTask;
        }
    }
}
