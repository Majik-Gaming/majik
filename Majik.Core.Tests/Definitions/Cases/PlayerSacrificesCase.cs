using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PlayerSacrificesCase : RecordCase<EffectDef.PlayerSacrifices>
{
    protected override EffectDef.PlayerSacrifices Make() =>
        new(new Drawers.TriggeringPlayer(EventPlayerWording.TargetingController), ObjectFilter.Is(CardType.Land));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.PlayerSacrifices(new Drawers.TriggeringPlayer(), ObjectFilter.Is(CardType.Land)),
        new EffectDef.PlayerSacrifices(new Drawers.TriggeringPlayer(EventPlayerWording.TargetingController),
            ObjectFilter.Is(CardType.Creature)),
    ];
}
