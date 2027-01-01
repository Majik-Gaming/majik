using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;

namespace Majik.Core.Payments;

/// <summary>What a spell counts in the mana actually spent on it (CR 106.1, 106.3, 601.2h).</summary>
public enum PaymentMeasure { Colors, OfColor, MostOfAColor, Treasure, Amounts }

/// <summary>The measure the spell reads, the proposal's count and the best count in its payment tier.</summary>
public readonly record struct PaymentPreferenceView(
    PaymentMeasure Measure, ManaColor? Color, int? AtLeast, int? AtMost, int? Proposed, int? Best)
{
    /// <summary>For <see cref="PaymentMeasure.Amounts"/>: the printed amounts, each of which counts one when it was spent.</summary>
    public IReadOnlyList<ManaCost>? Amounts { get; init; }
}

internal sealed record PaymentPreference(PaymentMeasure Measure, ManaColor? Color = null,
    int? AtLeast = null, int? AtMost = null)
{
    internal IReadOnlyList<ManaCost>? Amounts { get; private init; }

    /// <summary>"If {R}{R} was spent to cast it", once for each printed amount: the spell wants as many of them as one
    /// payment can meet (CR 601.2h, 603.4).</summary>
    internal static PaymentPreference OfAmounts(params string[] amounts) =>
        new(PaymentMeasure.Amounts) { Amounts = Array.ConvertAll(amounts, ManaCost.Parse) };

    // The payment is worth asking about when the pool alone does not settle it: with exactly the mana it needs
    // floating, every unit is spent whatever the spell counts.
    internal static bool LeavesAChoice(TotalCost cost, PaymentContext context) =>
        !cost.ManaToPay.IsZero && For(cost, context) is not null
        && !(cost.ManaToPay.PhyrexianPips.Count == 0
            && context.Payer.SpendablePool(cost.Spend) is var pool && pool.CanPay(cost.Match)
            && pool.Total == cost.Match.CheapestTotal);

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
            if (card.PaymentWish is { } printed) return printed;
            if (card.MayHavePrintedKeyword("Sunburst")) return new(PaymentMeasure.Colors);
        }

        return CastKeywordGrants.WantsTreasureMana(card, context.Payer) ? new(PaymentMeasure.Treasure, AtLeast: 1) : null;
    }

    internal static PaymentPreference? OfFace(FaceDef face)
    {
        for (var i = 0; i < face.Abilities.Count; i++)
        {
            if (face.Abilities[i] is Layers.AbilityDef.Keyword { Name: "Sunburst" }) return new(PaymentMeasure.Colors);
            if (face.Abilities[i] is OwnEntryCountersDef { PaymentWish: { } wish }) return wish;
            // A permanent's own entry reads what its spell was paid with (CR 106.1, 601.2h): converge.
            if (face.Abilities[i] is TriggeredAbilityDef { When: TriggerDef.EntersSelf, Effect.PaymentWish: { } entering })
                return entering;
        }

        return face.Spell?.Effect.PaymentWish;
    }

    internal int Count(PaymentPlan plan)
    {
        Span<int> colors = stackalloc int[(int)ManaColor.Generic];
        colors.Clear();
        var treasures = 0;
        foreach (var assignment in plan.Assignments)
        {
            colors[(int)assignment.Unit.Color]++;
            if (assignment.Unit.Treasure) treasures++;
        }
        if (Measure == PaymentMeasure.Treasure) return treasures;
        if (Amounts is { } amounts)
        {
            var met = 0;
            foreach (var amount in amounts)
            {
                var spent = true;
                for (var i = 0; i < (int)ManaColor.Colorless; i++) spent &= colors[i] >= Payment.Pips(amount, (ManaColor)i);
                if (spent) met++;
            }
            return met;
        }
        if (Color is { } named) return named is >= ManaColor.White and <= ManaColor.Colorless ? colors[(int)named] : 0;
        var count = 0;
        for (var i = 0; i < (int)ManaColor.Colorless; i++)
            count = Measure == PaymentMeasure.Colors ? count + (colors[i] > 0 ? 1 : 0) : Math.Max(count, colors[i]);
        return count;
    }

    internal PaymentPreferenceView View(int? proposed, int? best) => new(Measure, Color, AtLeast, AtMost, proposed, best) { Amounts = Amounts };
}
