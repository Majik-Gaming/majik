using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.26b. Untap the object named by the instruction.</summary>
    public sealed record Untap(Affected Who) : EffectDef
    {
        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: true, Temporary: true, LeavesTapped: false);

        // CR 603.5: "you may" is asked as the ability resolves.
        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.Target && targets is [var target] ? "untap " + target.Description : null;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.Untap({who})" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            Fx.UntapTogether(Who.Resolve(context).OfType<Permanent>().ToList(), effects: null);
            return ValueTask.CompletedTask;
        }
    }
}
