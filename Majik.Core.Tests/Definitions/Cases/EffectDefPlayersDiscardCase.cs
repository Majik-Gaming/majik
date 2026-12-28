using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefPlayersDiscardCase : RecordCase<EffectDef.PlayersDiscard>
{
    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.PlayersDiscard(new Drawers.Target(1), 2),
        new EffectDef.PlayersDiscard(new Drawers.Target(0), 3),
        new EffectDef.PlayersDiscard(new Drawers.Target(0), 2, ObjectFilter.Is(CardType.Land)),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.PlayersDiscard(new Drawers.Target(0), 0)),
        Refuse(() => new EffectDef.PlayersDiscard(new Drawers.Target(0), 1, ObjectFilter.Is(CardType.Land))),
    ];

    protected override EffectDef.PlayersDiscard Make() => new(new Drawers.Target(0), 2);
}
