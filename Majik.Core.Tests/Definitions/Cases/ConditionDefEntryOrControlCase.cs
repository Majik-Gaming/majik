using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefEntryOrControlCase : RecordCase<ConditionDef.EntryOrControl>
{
    private static readonly ConditionDef.SourceEnteredThisTurn Entry = new("this land");
    private static readonly ConditionDef.YouControl BasicLand = new(ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic));

    protected override ConditionDef.EntryOrControl Make() => new(Entry, BasicLand);

    internal override IEnumerable<object> Different() =>
        [new ConditionDef.EntryOrControl(Entry with { SpellsOutBattlefield = true }, BasicLand),
         new ConditionDef.EntryOrControl(Entry, new ConditionDef.YouControl(ObjectFilter.Is(CardType.Land)))];
}
