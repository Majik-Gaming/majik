using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Effects;

/// <summary>The keywords a permanent enters with because a replacement of its entry gives them (CR 614.1c; Riot,
/// CR 702.136a). The intent carries them until the entry commits, and the new object then has them with no duration.</summary>
internal static class EntryKeywords
{
    /// <summary>CR 611.2a. A grant to the new object, not an ability it has printed, so it is not copied and a copy
    /// effect on the object leaves it (CR 613.1f, 707.2).</summary>
    internal static ContinuousEffectDef Grant(params IEnumerable<string> keywords) => new(Selector.Source,
        [new LayerPart.Abilities(AbilityChange.AddKeywords([.. keywords]))], DurationDef.Indefinite);

    /// <summary>CR 702.10d and the like: a second instance of one of these keywords has no additional effect.</summary>
    internal static ZoneMoveIntent WithEntryKeyword(this ZoneMoveIntent intent, string keyword) =>
        intent.KeywordsOnEntry.Contains(keyword) ? intent
            : intent with { KeywordsOnEntry = new Seq<string>([.. intent.KeywordsOnEntry, keyword]) };
}
