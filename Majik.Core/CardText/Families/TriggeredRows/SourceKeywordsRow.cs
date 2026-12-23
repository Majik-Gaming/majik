using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>The source gains keywords until end of turn (CR 613.1f, 514.2).</summary>
internal sealed class SourceKeywordsRow : TriggerInstructionRow
{
    internal override string Id => "source-keywords";
    internal override TriggerOffer Needs => TriggerOffer.Source;
    internal override bool Records(EffectDef effect) => effect is EffectDef.GrantKeywords;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.GrantKeywords grant && IsGrant(grant);

    internal static bool IsGrant(EffectDef.GrantKeywords grant) =>
        grant.Who is Affected.ThisObject self && IsSource(self.PrintedReference)
        && grant.Duration == DurationDef.UntilEndOfTurn;
}
