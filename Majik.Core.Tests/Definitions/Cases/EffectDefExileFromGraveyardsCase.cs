using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefExileFromGraveyardsCase : RecordCase<EffectDef.ExileFromGraveyards>
{
    protected override EffectDef.ExileFromGraveyards Make() => new(new GraveyardCards.Target(0));

    internal override IEnumerable<object> Different() =>
        [new EffectDef.ExileFromGraveyards(new GraveyardCards.Target(1)),
            new EffectDef.ExileFromGraveyards(new GraveyardCards.ChosenBy(0)),
            new EffectDef.ExileFromGraveyards(new GraveyardCards.TargetPlayers(0),
                new EffectDef.LoseLife(LifeLosers.EachOpponent, new QuantityDef.ExiledGraveyardCount(ExiledGraveyardFilter.Creature)))];
}
