using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="EffectDef.EachPlayerSacrificesAll"/>.</summary>
internal sealed class EffectDefEachPlayerSacrificesAllCase : RecordCase<EffectDef.EachPlayerSacrificesAll>
{
    protected override EffectDef.EachPlayerSacrificesAll Make() => new(ObjectFilter.Is(CardType.Creature));

    internal override IEnumerable<object> Different() => [new EffectDef.EachPlayerSacrificesAll(ObjectFilter.Is(CardType.Land))];

    internal override IEnumerable<RefusedDefinition> Refused() =>
        [Refuse(() => new EffectDef.EachPlayerSacrificesAll(ObjectFilter.YouControl))];
}
