using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ZoneKeywordDefCase : FrameCase<ZoneKeywordDef>
{
    protected override ZoneKeywordDef Make() => new(new AbilityDef.Keyword(ZoneKeywords.Unearth), "{B}");

    protected override Shown<BuiltAbility> Built(ZoneKeywordDef frame)
    {
        var zone = frame.Marker.Name is ZoneKeywords.Transmute or ZoneKeywords.Reinforce ? ZoneType.Hand : ZoneType.Graveyard;
        return Shown<BuiltAbility>.Of(
            BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter), (frame.Marker.Name, frame.Parameter)),
            BuiltAbility.Of<ActivatedAbility>(ability => (ability.Definition, ActivationZone.Of(ability)), ((AbilityDef?)frame, zone)));
    }

    protected override Shown<CopySighting> OnACopy(ZoneKeywordDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(CopyReadings.OwnActivatedAbilities, frame));

    internal override IEnumerable<object> Different() =>
    [
        new ZoneKeywordDef(new AbilityDef.Keyword(ZoneKeywords.Transmute), "{1}{B}{B}"),
        new ZoneKeywordDef(new AbilityDef.Keyword(ZoneKeywords.Reinforce) { Value = 2 }, "2—{2}{W}"),
    ];
}
