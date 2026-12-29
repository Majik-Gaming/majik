using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AmassKeywordActionKindCase : RecordCase<KeywordActionKind.Amass>
{
    protected override KeywordActionKind.Amass Make() => new(CardSubtype.Goblin);
    internal override IEnumerable<object> Different() => [new KeywordActionKind.Amass(CardSubtype.Orc)];
}
