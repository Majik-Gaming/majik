using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ExileGraveyardCase : RecordCase<EffectDef.ExileGraveyard>
{
    protected override EffectDef.ExileGraveyard Make() => new(0,
        new EffectDef.LoseLife(LifeLosers.EachOpponent, new QuantityDef.ExiledGraveyardCount(ExiledGraveyardFilter.Creature)));

    internal override IEnumerable<object> Different() =>
        [Make() with { TargetSlot = 1 }, Make() with { Then = new EffectDef.LoseLife(LifeLosers.You, QuantityDef.Of(1)) }];
}
