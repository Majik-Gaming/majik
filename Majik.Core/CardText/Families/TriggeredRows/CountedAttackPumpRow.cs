using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>A declared attack gives an affected group +X/+X, where X is the distinct players you attacked this
/// turn (CR 508.3a, 508.6). WhereX fixes the value once and ModifyPt fixes the group (CR 608.2h, 611.2c).</summary>
internal sealed class CountedAttackPumpRow : TriggerInstructionRow
{
    internal const string Name = "counted-attack-pump";
    private const string WhereX = ", where X is ";
    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);
    private static readonly ObjectFilter Controlled = Creature & ObjectFilter.YouControl;
    private static readonly ObjectFilter Attacking = Creature & ObjectFilter.Attacking;
    private static readonly ObjectFilter AttackingControlled = Attacking & ObjectFilter.YouControl;

    internal override string Id => Name;

    internal override bool Records(EffectDef effect) => effect is EffectDef.WhereX { Then: EffectDef.ModifyPt };

    internal override bool Matches(EffectDef effect) => PumpOf(effect) is not null;

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Attack | TriggerOffer.Source;

    internal override bool Joins(EffectDef effect) => false;

    internal static EffectDef.ModifyPt? PumpOf(EffectDef effect) =>
        effect is EffectDef.WhereX
        {
            Amount: QuantityDef.OpponentsAttackedThisTurn,
            Then: EffectDef.ModifyPt
            {
                Who: Affected.Each { ManaValue: null, Filter: ZoneSelector { Zone: ZoneType.Battlefield, Filter: var filter } },
                Power: QuantityDef.X, Toughness: QuantityDef.X, DurationFirst: false,
            } pump,
        } && pump.Duration == DurationDef.UntilEndOfTurn && IsGroup(filter) ? pump : null;

    private static bool IsGroup(ObjectFilter filter)
    {
        if (filter is ObjectFilter.And { B: ObjectFilter.NotTheSource } other) filter = other.A;
        return filter == Controlled || filter == Attacking || filter == AttackingControlled;
    }

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var at = phrase.Text.LastIndexOf(WhereX, StringComparison.Ordinal);
        if (at < 0 || !phrase.Text.AsSpan(0, at).EndsWith(" +X/+X until end of turn", StringComparison.Ordinal)
            || session.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = phrase.Text[(at + WhereX.Length)..] })
                is not QuantityDef.OpponentsAttackedThisTurn amount)
            return null;
        // A target-shaped near miss must leave no slot for another row's reading.
        var probe = Grammar.Engine.Start(phrase.Card ?? session.Card);
        if (probe.Read<EffectDef.ModifyPt>(NodeKind.Effect, phrase with { Text = phrase.Text[..at] }) is not { } pump)
            return null;
        var effect = new EffectDef.WhereX(amount, pump);
        return Matches(effect) ? effect : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.WhereX bound && Matches(bound)
            ? renderer.Render(NodeKind.Effect, bound.Then) + WhereX + renderer.Render(NodeKind.Quantity, bound.Amount) : null;
}
