using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>CR 702.34a. Flashback, with its whole printed cost in printed order: at most one mana cost, first, then the
/// parts of <see cref="FlashbackCostRows"/>.</summary>
internal sealed record FlashbackDef(Seq<CostDef> Costs) : FrameDef
{
    public const string KeywordName = "Flashback";

    public Seq<CostDef> Costs { get; } = FlashbackKeywordFamily.Print(Costs) is not null ? Costs
        : throw new ArgumentException("A flashback cost is mana and the parts of the flashback cost rows.", nameof(Costs));

    internal override void Materialize(FrameBuildContext context)
    {
        var printed = FlashbackKeywordFamily.Print(Costs)!;
        context.PrintedFlashback(FlashbackDescriptor.Of(Costs, printed));
        context.AddMarker(new KeywordAbility(KeywordName, context.Card, context.Owner) { Parameter = printed });
    }
}
