using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>CR 702.62a: the special action from hand and both abilities that function in exile.</summary>
internal sealed record SuspendDef(int TimeCounters, string Mana) : FrameDef
{
    public int TimeCounters { get; } = TimeCounters > 0 ? TimeCounters
        : throw new ArgumentOutOfRangeException(nameof(TimeCounters));

    public string Mana { get; } = ManaCostFamily.IsFixedCost(Mana) ? Mana
        : throw new ArgumentException("Suspend requires a fixed mana cost.", nameof(Mana));

    internal override void Materialize(FrameBuildContext context)
    {
        context.PrintedSuspend(new SuspendAlternativeCost(TimeCounters, ManaCost.Parse(Mana)));
        context.AddMarker(new KeywordAbility(SuspendAbility.Keyword, context.Card, context.Owner, TimeCounters)
        {
            Parameter = SuspendOracleParser.Parameters(TimeCounters, Mana),
        });
        foreach (var trigger in SuspendAbility.Build(context.Card, context.Owner))
            context.Add(trigger);
    }
}
