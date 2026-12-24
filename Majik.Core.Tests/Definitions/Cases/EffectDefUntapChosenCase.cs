using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefUntapChosenCase : RecordCase<EffectDef.UntapChosen>
{
    private static Affected.Each Lands => new(Selector.Permanents(ObjectFilter.Is(CardType.Land)));

    protected override EffectDef.UntapChosen Make() => new(Lands, 3);

    internal override IEnumerable<object> Different() =>
        [new EffectDef.UntapChosen(Lands, 2),
            new EffectDef.UntapChosen(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Artifact))), 3)];
}
