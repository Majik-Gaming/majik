using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefSpellCastOrCopiedCase : RecordCase<TriggerDef.SpellCastOrCopied>
{
    protected override TriggerDef.SpellCastOrCopied Make() => new(InstantOrSorcery());

    internal override IEnumerable<object> Different() =>
    [
        new TriggerDef.SpellCastOrCopied(new CostSpellFilter.Type(CardType.Instant)),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        // CR 601.2i: the filter is one the spell alone answers.
        Refuse(() => new TriggerDef.SpellCastOrCopied(new CostSpellFilter.ChosenType())),
        Refuse(() => new TriggerDef.SpellCastOrCopied(null!)),
    ];

    private static CostSpellFilter InstantOrSorcery() =>
        new CostSpellFilter.Either(new CostSpellFilter.Type(CardType.Instant), new CostSpellFilter.Type(CardType.Sorcery), UsesAnd: false);
}
