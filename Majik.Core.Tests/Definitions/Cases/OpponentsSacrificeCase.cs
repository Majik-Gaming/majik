using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class OpponentsSacrificeCase : RecordCase<EffectDef.OpponentsSacrifice>
{
    protected override EffectDef.OpponentsSacrifice Make() => new(!ObjectFilter.Token & ObjectFilter.Is(CardType.Creature));

    internal override IEnumerable<object> Different() => [new EffectDef.OpponentsSacrifice(!ObjectFilter.Token)];
}
