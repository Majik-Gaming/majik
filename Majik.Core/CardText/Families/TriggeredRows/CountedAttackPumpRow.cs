using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>A declared attack gives an affected group +X/+X, where X is the distinct players you attacked this
/// turn (CR 508.3a, 508.6), or the source's counters for other creatures of a given base size.
/// WhereX fixes the value once and ModifyPt fixes the group (CR 608.2h, 611.2c).</summary>
internal sealed class CountedAttackPumpRow : TriggerInstructionRow
{
    internal const string Name = "counted-attack-pump";
    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);
    private static readonly ObjectFilter Controlled = Creature & ObjectFilter.YouControl;
    private static readonly ObjectFilter Attacking = Creature & ObjectFilter.Attacking;
    private static readonly ObjectFilter AttackingControlled = Attacking & ObjectFilter.YouControl;
    private const string SourceCounterWords = "the number of +1/+1 counters on ";

    internal override string Id => Name;

    internal override bool Records(EffectDef effect) => effect is EffectDef.WhereX { Then: EffectDef.ModifyPt };

    internal override bool Matches(EffectDef effect) => PumpOf(effect) is not null;

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Attack | TriggerOffer.Source;

    internal override bool Joins(EffectDef effect) => false;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.WhereX { Amount: QuantityDef.SourceCounters }
        || trigger is TriggerDef.AttacksSelf { While: null } && condition is null;

    internal static EffectDef.ModifyPt? PumpOf(EffectDef effect) =>
        effect is EffectDef.WhereX
        {
            Amount: var amount,
            Then: EffectDef.ModifyPt
            {
                Who: Affected.Each { ManaValue: null, Filter: ZoneSelector { Zone: ZoneType.Battlefield, Filter: var filter } },
                Power: QuantityDef.X, Toughness: QuantityDef.X, DurationFirst: false,
            } pump,
        } && pump.Duration == DurationDef.UntilEndOfTurn && MatchesAmount(amount, filter) ? pump : null;

    private static bool MatchesAmount(QuantityDef amount, ObjectFilter filter) =>
        amount is QuantityDef.OpponentsAttackedThisTurn ? IsGroup(filter)
        : amount is QuantityDef.SourceCounters { Counter: var counter, XWording: true }
            && counter == CounterType.PlusOnePlusOne
            && filter is ObjectFilter.And(ObjectFilter.And(var own, ObjectFilter.NotTheSource), ObjectFilter.BaseSize)
            && own == Controlled;

    private static bool IsGroup(ObjectFilter filter)
    {
        if (filter is ObjectFilter.And { B: ObjectFilter.NotTheSource } other) filter = other.A;
        return filter == Controlled || filter == Attacking || filter == AttackingControlled;
    }

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        const string PumpWords = " +X/+X until end of turn";
        var separator = phrase.Text.IndexOf(PumpWords + CountedSentence.WhereX, StringComparison.Ordinal);
        if (separator < 0) return null;
        var end = separator + PumpWords.Length;
        var noun = phrase.Text[(end + CountedSentence.WhereX.Length)..];
        var amount = noun.StartsWith(SourceCounterWords, StringComparison.Ordinal)
            && SelfReference.IsWholeReference(noun[SourceCounterWords.Length..], phrase.Card ?? session.Card)
            ? new QuantityDef.SourceCounters(CounterType.PlusOnePlusOne, noun[SourceCounterWords.Length..]) { XWording = true }
            : CountedSentence.ReadWhereX(phrase, session)?.Amount;
        if (amount is not (QuantityDef.SourceCounters or QuantityDef.OpponentsAttackedThisTurn)) return null;
        // A target-shaped near miss must leave no slot for another row's reading.
        var probe = Grammar.Engine.Start(phrase.Card ?? session.Card);
        if (probe.Read<EffectDef.ModifyPt>(NodeKind.Effect, phrase with { Text = phrase.Text[..end] }) is not { } pump)
            return null;
        var effect = new EffectDef.WhereX(amount, pump);
        return Matches(effect) ? effect : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.WhereX bound && Matches(bound)
            ? renderer.Render(NodeKind.Effect, bound.Then) + CountedSentence.WhereX
                + (bound.Amount.SourceCountWords ?? renderer.Render(NodeKind.Quantity, bound.Amount)) : null;
}
