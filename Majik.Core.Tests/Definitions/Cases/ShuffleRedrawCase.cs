using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ShuffleRedrawCase : RecordCase<EffectDef.ShuffleRedraw>
{
    protected override EffectDef.ShuffleRedraw Make() =>
        new(new Drawers.Each(DamagedPlayers.Each), ShuffleSources.HandAndGraveyard, 7);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.ShuffleRedraw(null, ShuffleSources.HandAndGraveyard, 7),
        new EffectDef.ShuffleRedraw(new Drawers.Each(DamagedPlayers.Each), ShuffleSources.Graveyard, 7),
        new EffectDef.ShuffleRedraw(new Drawers.Each(DamagedPlayers.Each), ShuffleSources.HandAndGraveyard, null),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
        [Refuse(() => new EffectDef.ShuffleRedraw(null, ShuffleSources.Hand, -1))];
}
