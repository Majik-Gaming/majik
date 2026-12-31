using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CostDefCastChoiceCase : RecordCase<CostDef.CastChoice>
{
    protected override CostDef.CastChoice Make() => new(Seq.Of<CostDef>(new CostDef.Life(3), new CostDef.Mana("{2}")));
    internal override IEnumerable<object> Different() => [new CostDef.CastChoice(Seq.Of<CostDef>(new CostDef.Discard(1), new CostDef.Life(3)))];
}

internal sealed class CostDefRevealCastCardCase : RecordCase<CostDef.RevealCastCard>
{
    protected override CostDef.RevealCastCard Make() => new(CardSubtype.Merfolk);
    internal override IEnumerable<object> Different() => [new CostDef.RevealCastCard(Colorless: true)];
}

internal sealed class CostDefBeholdCastCardCase : RecordCase<CostDef.BeholdCastCard>
{
    protected override CostDef.BeholdCastCard Make() => new(CardSubtype.Dragon);
    internal override IEnumerable<object> Different() => [new CostDef.BeholdCastCard(CardSubtype.Merfolk)];
}

internal sealed class CostDefForageCase : RecordCase<CostDef.Forage>
{
    protected override CostDef.Forage Make() => new();
}
