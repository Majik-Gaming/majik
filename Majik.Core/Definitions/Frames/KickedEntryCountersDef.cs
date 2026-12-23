using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>"If [this] was kicked, it enters with [Count] +1/+1 counters on it[ and with Keyword]." The counters are a
/// replacement of this entry (CR 614.1c), for the permanent the kicked spell became (CR 702.33d, 702.33e). The keyword
/// is an ability of that object: whether it was kicked is settled when it enters (CR 400.7d), and a copy of it was not
/// (CR 707.2). <paramref name="LinkedCardName"/> is the card whose kicker the line refers to.</summary>
internal sealed record KickedEntryCountersDef(int Count, string? GrantedKeyword, string LinkedCardName) : FrameDef
{
    public int Count { get; } = Count > 0 ? Count : throw new ArgumentOutOfRangeException(nameof(Count));

    private bool Kicked(object? entering) =>
        entering is Card { WasKicked: true } card && card.PrintedName == LinkedCardName;

    internal override void Materialize(FrameBuildContext context)
    {
        context.Replace(new EntersWithCountersReplacement(context.Card, _ => CounterType.PlusOnePlusOne,
            intent => Kicked(intent.Card) ? Count : 0));

        if (GrantedKeyword is not { } keyword) return;
        var effect = ContinuousEffectDef.Of(Selector.SourceMatching(ObjectFilter.Any),
            new LayerPart.Abilities(AbilityChange.Add([new AbilityDef.Keyword(keyword)])));
        context.WhileOnBattlefield(this,
            source => Kicked(source) ? [new DefinedStaticEffect(effect, Layer.Abilities, source)] : [],
            requireAbility: true);
    }
}
