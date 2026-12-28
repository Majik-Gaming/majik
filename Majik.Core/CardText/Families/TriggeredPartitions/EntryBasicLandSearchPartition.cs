using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class EntryBasicLandSearchPartition : TriggeredLinePartition
{
    internal const string Name = "entry-basic-land-search";
    internal override string Id => Name;

    private static readonly EffectDef.SearchForLands TwoBasicLandsTapped =
        new(LandQuality.Of(basic: true, []), FoundLandsGo.OntoTheBattlefieldTapped) { Count = 2, UpTo = true };

    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.SearchForLands
        { Zones: Zones.SearchZones.Library };

    // CR 603.2, 701.23b, 701.24. Entry grants one search for up to two basics, with a tapped move and a shuffle.
    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelf { PrintedReference: "this enchantment" },
        Optional: false, If: null, Word: null, Targets.Count: 0,
    } && frame.Effect == TwoBasicLandsTapped;
}
