using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Destroy [who]" (CR 701.8a): each permanent named that is still on the battlefield goes to its owner's
    /// graveyard, all of them at the same time (CR 603.10a). Indestructible permanents stay (CR 702.12b), and a
    /// regeneration shield or another replacement of the destruction applies (CR 701.19, 614.1). The targets are
    /// rechecked before this reads them (CR 608.2b).</summary>
    public sealed record Destroy(Affected Who) : EffectDef
    {
        internal override string? SelfWords => Who.SelfWords;
        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.Destroy({who})" : null;
        internal override IEnumerable<LinkDef> Links => Who.Links;
        internal override BotIntent Intent => BotIntent.Removal;
        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: false, Temporary: false);

        internal override ValueTask Resolve(EffectContext context)
        {
            var permanents = new List<ICard>();
            foreach (var pick in Who.Resolve(context))
                if (pick is Permanent { Zone: ZoneType.Battlefield } permanent)
                    permanents.Add(permanent);
            return permanents.Count == 0
                ? ValueTask.CompletedTask
                : Fx.MoveToGraveyardAsync(permanents, ZoneMoveReason.Destroy, context.Resolution);
        }
    }
}
