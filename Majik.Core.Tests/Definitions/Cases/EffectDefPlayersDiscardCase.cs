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
        new EffectDef.PlayersDiscard(new Drawers.Target(0), 2, AtRandom: true),
        new EffectDef.PlayersDiscard(new Drawers.Target(0), 1, Amount: DiscardAmount.AnnouncedX, AtRandom: true),
        new EffectDef.PlayersDiscard(new Drawers.You(), 1, Amount: DiscardAmount.Hand),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.PlayersDiscard(new Drawers.Target(0), 0)),
        Refuse(() => new EffectDef.PlayersDiscard(new Drawers.Target(0), 1, ObjectFilter.Is(CardType.Land))),
    ];

    protected override EffectDef.PlayersDiscard Make() => new(new Drawers.Target(0), 2);
}
