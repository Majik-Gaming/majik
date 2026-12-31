using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefWatchedDamageCase : RecordCase<TriggerDef.WatchedDamage>
{
    protected override TriggerDef.WatchedDamage Make() => new(new(DamageSubjectKind.Any),
        new(DamageSubjectKind.Permanent, What: ObjectFilter.Is(CardType.Creature)),
        DamageFrequency.Recipient, Receiving: true);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { To = new(DamageSubjectKind.Player, TriggerPlayer.AnOpponent), Kind = DealtDamage.Noncombat },
        Make() with { By = new(DamageSubjectKind.Source, TriggerPlayer.You), Frequency = DamageFrequency.Pair, Minimum = 3 },
        Make() with { To = Make().To with { Host = new(Attachment.Enchanted) }, OrTapped = true },
    ];
}
