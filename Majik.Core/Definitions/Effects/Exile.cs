using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Exile [who]" (CR 406.1, 701.13a): each permanent named that is still on the battlefield is exiled, all of
    /// them at the same time (CR 603.10a). Indestructible does not stop it (CR 702.12b), and a zone-change replacement
    /// applies (CR 614.1). The targets are rechecked before this reads them (CR 608.2b).</summary>
    public sealed record Exile(Affected Who) : EffectDef
    {
        internal override string? SelfWords => Who.SelfWords;
        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.Exile({who})" : null;
        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.Target && targets is [var target] ? "exile " + target.Description : null;

        internal override IEnumerable<LinkDef> Links => Who.Links;
        internal override Affected.Each? Removes => Who as Affected.Each;
        internal override BotIntent Intent => Who is Affected.Each ? BotIntent.Wrath : BotIntent.Removal;
        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: false, Temporary: false);

        internal override ValueTask Resolve(EffectContext context)
        {
            var permanents = OnTheBattlefield(Who, context);
            return permanents.Count == 0 ? ValueTask.CompletedTask : Fx.MoveToExileAsync(permanents, context.Resolution);
        }
    }
}
