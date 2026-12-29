using Majik.Core.Abilities;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuotedAbilityDefCase : FrameCase<QuotedAbilityDef>
{
    protected override QuotedAbilityDef Make() =>
        new(Seq.Of<AbilityDef>(new AbilityDef.Keyword(CombatAbilities.CantBlock)), TokenQuoteJoin.With,
            new CardText.LineReading(CardText.BlockingRestrictionFamily.FamilyName, "cant-block", Self: "This token"));

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Join = TokenQuoteJoin.ItHas },
        Make() with { Abilities = Seq.Of<AbilityDef>(new AbilityDef.Keyword(CombatAbilities.Unblockable)) },
    ];

    protected override Shown<BuiltAbility> Built(QuotedAbilityDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(ability => ability.Keyword, CombatAbilities.CantBlock));

    private static readonly CopyReading CopiedRestriction = new("its printed blocking restriction",
        (copy, _) => copy.Abilities.OfType<KeywordAbility>().Where(ability => ability.Keyword == CombatAbilities.CantBlock)
            .Select(ability => (object?)ability.Keyword), eachOnce: true);

    protected override Shown<CopySighting> OnACopy(QuotedAbilityDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(CopiedRestriction, CombatAbilities.CantBlock));
}
