using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GraveyardKeywordCastDefCase : FrameCase<GraveyardKeywordCastDef>
{
    protected override GraveyardKeywordCastDef Make() => new(AlternativePriceKeyword.Blitz);

    internal override IEnumerable<object> Different() => [new GraveyardKeywordCastDef(AlternativePriceKeyword.Warp)];

    protected override Shown<BuiltAbility> Built(GraveyardKeywordCastDef frame) =>
        Shown<BuiltAbility>.Nothing("CR 113.6, 601.3: a permission of the card in its graveyard, not an ability of the permanent.");

    protected override Shown<CopySighting> OnACopy(GraveyardKeywordCastDef frame) =>
        Shown<CopySighting>.Nothing("CR 707.2: the permission is used from a graveyard, where no copy is cast.");
}
