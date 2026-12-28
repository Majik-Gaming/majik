using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PutOwnedCommanderCase : RecordCase<EffectDef.PutOwnedCommander>
{
    protected override EffectDef.PutOwnedCommander Make() => new(ZoneType.Hand, Optional: false);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.PutOwnedCommander(ZoneType.Hand, Optional: true),
        new EffectDef.PutOwnedCommander(ZoneType.Battlefield, Optional: false),
        new EffectDef.PutOwnedCommander(ZoneType.Battlefield, Optional: true, HasteAndReturn: true),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.PutOwnedCommander(ZoneType.Graveyard, false, false)),
        Refuse(() => new EffectDef.PutOwnedCommander(ZoneType.Hand, false, true)),
    ];
}
