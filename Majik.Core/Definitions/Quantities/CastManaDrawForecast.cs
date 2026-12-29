using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>How bots size the draw and life loss from a spell's payment, for their existing draw and life-loss judges.</summary>
public static class CastManaDrawForecast
{
    /// <summary>Before payment, use the maximum allowed by the cast's price (CR 106.1a, 601.2f–h).</summary>
    public static SpellDefinition? BeforePayment(SpellDefinition? definition, GameContext game, Player caster, ICard source,
        bool free, IAlternativeCost? alternative = null, IReadOnlyList<IAdditionalCost>? additional = null)
    {
        if (definition?.Effect is not { } effect || !Reads(effect)) return definition;
        alternative ??= free ? new CastFromExileAlternativeCost("Cast without paying its mana cost", ManaCost.Zero) : null;
        var price = TotalCost.ForCast(source, caster, game.AllPlayers, alternative, additional, activePlayer: game.ActivePlayer);
        var context = PaymentContext.For(caster);
        var wish = new PaymentPreference(PaymentMeasure.Colors);
        var cap = CastManaDrawPolicy.Cap(game, caster, source, definition);
        var plan = Payment.Propose(price, context, null, out _, wish, cap);
        return WithCount(definition, plan is null ? Math.Min(5, price.ManaToPay.MaximumManaPayment) : wish.Count(plan));
    }

    /// <summary>Whether this is a draw whose count comes from the colors paid.</summary>
    public static bool Reads(EffectDef? effect) =>
        effect is EffectDef.Sequence
        {
            Steps: [EffectDef.Draw { Count: QuantityDef.CastManaSpent.Colors },
                EffectDef.LoseLife { Who: LifeLosers.You, Amount: QuantityDef.CastManaSpent.Colors }
                or EffectDef.Discard { UnlessKind: null }],
        };

    /// <summary>Make the count explicit for a forecast only. Resolving the spell still reads the receipt.</summary>
    public static SpellDefinition WithCount(SpellDefinition definition, int count) =>
        definition.Effect is { } effect ? definition with { Effect = Project(effect, count) } : definition;

    private static EffectDef Project(EffectDef effect, int count)
    {
        if (!Reads(effect) || effect is not EffectDef.Sequence { Steps: [EffectDef.Draw draw, var next] }) return effect;
        var fixedCount = new QuantityDef.Fixed(count);
        return new EffectDef.Sequence(Seq.Of<EffectDef>(draw with { Count = fixedCount },
            next is EffectDef.LoseLife loss ? new EffectDef.LoseLife(loss.Who, fixedCount) : next));
    }

    /// <summary>A spell on the stack has an exact paid amount, including zero for a copy (CR 707.10).</summary>
    public static SpellDefinition? OnStack(SpellDefinition? definition, Spells.Spell spell) =>
        definition is not null && Reads(definition.Effect)
            ? WithCount(definition, spell.ManaSpent.IsEmpty ? 0 : spell.ManaSpent.DistinctColors.Count) : definition;
}
