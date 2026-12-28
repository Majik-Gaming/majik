using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefHandEntryWithEndStepCase : RecordCase<EffectDef.HandEntryWithEndStep>
{
    protected override EffectDef.HandEntryWithEndStep Make() =>
        new(new EffectDef.MayPutFromHand(new CostSpellFilter.Type(CardType.Creature)), new EntrantAtNextEndStep.BottomThenDraw());

    internal override IEnumerable<object> Different() =>
        [Make() with { Entry = new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard()) }];
}

internal sealed class EntrantAtNextEndStepBottomThenDrawCase : RecordCase<EntrantAtNextEndStep.BottomThenDraw>
{
    protected override EntrantAtNextEndStep.BottomThenDraw Make() => new();
}
