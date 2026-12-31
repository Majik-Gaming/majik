using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DamageSubjectCase : RecordCase<DamageSubject>
{
    protected override DamageSubject Make() =>
        new(DamageSubjectKind.Permanent, TriggerPlayer.You, ObjectFilter.Is(CardType.Creature));

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Kind = DamageSubjectKind.Source },
        Make() with { Whose = TriggerPlayer.AnOpponent },
        Make() with { What = ObjectFilter.Is(CardType.Artifact) },
        Make() with { Host = new(Attachment.Enchanted) },
        Make() with { Another = true },
        new DamageSubject(DamageSubjectKind.Self, Self: "Ripjaw Raptor"),
    ];
}
