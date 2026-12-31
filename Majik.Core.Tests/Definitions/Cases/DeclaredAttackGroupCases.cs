using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefDeclaredGroupCase : RecordCase<TriggerDef.DeclaredGroup>
{
    protected override TriggerDef.DeclaredGroup Make() =>
        new(TriggerDef.DeclaredGroupForm.YourCreaturesAttackPlayer, ObjectFilter.Is(CardSubtype.Merfolk));

    internal override IEnumerable<object> Different() =>
        [Make() with { Form = TriggerDef.DeclaredGroupForm.YouAttackPlayer },
            Make() with { With = ObjectFilter.Is(CardSubtype.Halfling) }, Make() with { AtLeast = 2 }];
}

internal sealed class AffectedDeclaredAttackersCase : RecordCase<Affected.DeclaredAttackers>
{
    protected override Affected.DeclaredAttackers Make() => new();

    internal override IEnumerable<object> Different() => [new Affected.DeclaredAttackers(true)];
}
