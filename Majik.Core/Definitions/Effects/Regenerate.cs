using Majik.Core.Cards;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Regenerate [who]" (CR 701.19a): each permanent named that is still on the battlefield gets one regeneration
    /// shield, a replacement of its next destruction this turn (CR 614.8). The one way a definition or a card read from its
    /// text makes a shield. The source that has left, or is a new object since, is not named (CR 400.7).</summary>
    public sealed record Regenerate(Affected Who) : EffectDef
    {
        public override CastMoment? DescribeCastMoment() => new(CastNeed.ThreatenedOwn, Who);

        internal override string? SelfWords => Who.SelfWords;
        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.Regenerate({who})" : null;
        internal override IEnumerable<LinkDef> Links => Who.Links;
        internal override BotIntent Intent => BotIntent.Protection;

        internal override ValueTask Resolve(EffectContext context)
        {
            foreach (var pick in Who.Resolve(context))
                if (pick is Permanent { Zone: Zones.ZoneType.Battlefield } permanent)
                    permanent.AddRegenerationShield();
            return ValueTask.CompletedTask;
        }
    }
}
