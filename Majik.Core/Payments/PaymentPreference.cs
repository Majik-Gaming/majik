using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;

namespace Majik.Core.Payments;

/// <summary>What a spell counts in the mana actually spent on it (CR 106.1, 106.3, 601.2h).</summary>
public enum PaymentMeasure { Colors, OfColor, MostOfAColor, Treasure }

/// <summary>The measure the spell reads, the proposal's count and the best count in its payment tier.</summary>
public readonly record struct PaymentPreferenceView(
    PaymentMeasure Measure, ManaColor? Color, int? AtLeast, int? AtMost, int? Proposed, int? Best);

internal readonly record struct PaymentPreference(PaymentMeasure Measure, ManaColor? Color = null,
    int? AtLeast = null, int? AtMost = null)
{
    internal static PaymentPreference? For(TotalCost cost, PaymentContext context)
    {
        ArgumentNullException.ThrowIfNull(cost);
        ArgumentNullException.ThrowIfNull(context);
        if (cost.Spell is not Card card || cost.Spend.Spell is null || card.HasFaceDownCastFace) return null;

        if (card.Definition is { } definition)
        {
            if (card.CastFace?.Selection != FaceSelection.Back && OfFace(definition.Faces[0]) is { } front) return front;
            if (card.CastFace?.Selection is FaceSelection.Back or FaceSelection.Both
                && definition.Faces.Count > 1 && OfFace(definition.Faces[1]) is { } back) return back;
        }
        else
        {
            if (card.MayHavePrintedKeyword("Sunburst")) return new(PaymentMeasure.Colors);
        }

        return CastKeywordGrants.WantsTreasureMana(card, context.Payer) ? new(PaymentMeasure.Treasure, AtLeast: 1) : null;
    }

    internal static PaymentPreference? OfFace(FaceDef face)
    {
        for (var i = 0; i < face.Abilities.Count; i++)
        {
            if (face.Abilities[i] is Layers.AbilityDef.Keyword { Name: "Sunburst" }) return new(PaymentMeasure.Colors);
            if (face.Abilities[i] is not OwnEntryCountersDef entry) continue;
            if (entry.Condition is ConditionDef.CountAtLeast { Count: var count, Minimum: var minimum }
                && FromCount(count) is { } threshold)
                return entry.Unless ? threshold with { AtMost = minimum - 1 } : threshold with { AtLeast = minimum };
            if (FromCount(entry.Amount) is { } amount) return amount;
        }

        return OfEffect(face.Spell?.Effect);
    }

    private static PaymentPreference? OfEffect(EffectDef? effect)
    {
        switch (effect)
        {
            case EffectDef.Draw draw:
                return FromCount(draw.Count);
            case EffectDef.PlayersDraw draw:
                return FromCount(draw.Count);
            case EffectDef.Conditional { Condition: ConditionDef.CountAtLeast test } when FromCount(test.Count) is { } threshold:
                return threshold with { AtLeast = test.Minimum };
            case EffectDef.Conditional conditional:
                return OfEffect(conditional.Then);
            case EffectDef.Sequence sequence:
                for (var i = 0; i < sequence.Steps.Count; i++)
                    if (OfEffect(sequence.Steps[i]) is { } step) return step;
                break;
        }
        return null;
    }

    internal static PaymentPreference? FromCount(QuantityDef count) => count switch
    {
        QuantityDef.CastManaSpent.Colors => new(PaymentMeasure.Colors),
        QuantityDef.CastManaSpent.OfColor named => new(PaymentMeasure.OfColor, named.Color),
        QuantityDef.CastManaSpent.MostOfAColor => new(PaymentMeasure.MostOfAColor),
        QuantityDef.Scaled { Multiplier: > 0 } scaled => FromCount(scaled.Inner),
        _ => null,
    };

    internal int Count(PaymentPlan plan)
    {
        Span<int> colors = stackalloc int[6];
        var treasures = 0;
        foreach (var assignment in plan.Assignments)
        {
            colors[(int)assignment.Unit.Color]++;
            if (assignment.Unit.Treasure) treasures++;
        }
        if (Measure == PaymentMeasure.Treasure) return treasures;
        if (Color is { } named) return colors[(int)named];
        var count = 0;
        for (var i = 0; i < (int)ManaColor.Colorless; i++)
            count = Measure == PaymentMeasure.Colors ? count + (colors[i] > 0 ? 1 : 0) : Math.Max(count, colors[i]);
        return count;
    }

    internal PaymentPreferenceView View(int? proposed, int? best) => new(Measure, Color, AtLeast, AtMost, proposed, best);
}
