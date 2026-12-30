using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>The qualities an instruction lets its controller choose from as it resolves (CR 608.2d, 702.16a).</summary>
public enum ProtectionChoice
{
    /// <summary>"The color of your choice".</summary>
    Color,

    /// <summary>"Colorless or from the color of your choice". Colorless is a quality, not a color (CR 105.2c).</summary>
    ColorlessOrColor,

    /// <summary>"Artifacts or from the color of your choice".</summary>
    ArtifactsOrColor,
}

public abstract partial record EffectDef
{
    /// <summary>"[Who] gains protection from [a quality of your choice] until end of turn". The controller of the spell or
    /// ability chooses as it resolves (CR 608.2d), after its targets were declared and checked (CR 608.2b); the grant is a
    /// layer 6 effect until cleanup (CR 613.1f, 514.2). Nobody is asked when nothing is left to protect.</summary>
    public sealed record GainChosenProtection(Affected Who, ProtectionChoice Choice) : EffectDef
    {
        internal override string? SelfWords => Who.SelfWords;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override BotIntent Intent => BotIntent.Protection;

        // A spell does nothing for anyone unthreatened, so a bot keeps it (CR 702.16b).
        public override CastMoment? DescribeCastMoment() => new(CastNeed.ThreatenedOwn, Who);

        /// <summary>What its controller chooses from.</summary>
        internal ImmutableArray<object> Options => Choice switch
        {
            ProtectionChoice.Color => ChosenProtection.Colors,
            ProtectionChoice.ColorlessOrColor => ChosenProtection.ColorsAndColorless,
            ProtectionChoice.ArtifactsOrColor => ChosenProtection.ColorsAndArtifacts,
            _ => throw new NotSupportedException($"No such choice of protection: {Choice}."),
        };

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.GainChosenProtection({who}, ProtectionChoice.{Choice})" : null;

        internal override ValueTask Resolve(EffectContext context) =>
            ChosenProtection.GrantChosenAsync(context.Resolution, context.Controller, context.SourceName,
                Who.Resolve(context).OfType<Permanent>(), Options);
    }
}
