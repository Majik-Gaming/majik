using Majik.Core.CardText;

namespace Majik.Core.Definitions;

/// <summary>Which cards of the current top-card reveal an instruction counts (CR 608.2h).</summary>
public enum RevealedTopFilter
{
    Any,
    Nonland,
    Creature,
}

public abstract partial record QuantityDef
{
    /// <summary>The number of cards that met the filter when revealed (CR 608.2h).</summary>
    public sealed record RevealedTopCount : QuantityDef
    {
        public RevealedTopCount(RevealedTopFilter filter)
        {
            Filter = filter is RevealedTopFilter.Any or RevealedTopFilter.Nonland or RevealedTopFilter.Creature
                ? filter
                : throw new ArgumentOutOfRangeException(nameof(filter));
        }

        public RevealedTopFilter Filter { get; }

        internal override int Evaluate(EffectContext context)
        {
            var count = 0;
            foreach (var card in context.RevealedTopCards)
                if (Filter == RevealedTopFilter.Any || Filter == RevealedTopFilter.Nonland && !card.IsLand
                    || Filter == RevealedTopFilter.Creature && card.IsCreature)
                    count++;
            return count;
        }

        internal override string CountedNoun(bool plural) => Filter switch
        {
            RevealedTopFilter.Nonland => plural ? "nonland cards revealed this way" : "nonland card revealed this way",
            RevealedTopFilter.Creature => plural ? "creature cards revealed this way" : "creature card revealed this way",
            _ => plural ? "cards revealed this way" : "card revealed this way",
        };

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.RevealedTopCount(RevealedTopFilter.{Filter})";
    }

    /// <summary>The greatest mana value of the cards as revealed, or zero if none were revealed
    /// (CR 107.2, 202.3, 608.2h).</summary>
    /// <param name="ForController">Counts only the card its own player revealed: the controller's, or, where
    /// <see cref="EffectDef.LoseLife"/> takes life from each player ("loses life equal to that card's mana value"), each
    /// player's own.</param>
    public sealed record RevealedTopMaxManaValue(bool ForController = false) : QuantityDef
    {
        internal override int ForLifeChange(LibraryTakeProbe probe) => probe.RevealedManaValue ?? base.ForLifeChange(probe);

        internal override int Evaluate(EffectContext context)
        {
            var maximum = 0;
            foreach (var card in context.RevealedTopCards)
                if (!ForController || card.PlayerId == context.Controller.Id)
                    maximum = Math.Max(maximum, card.ManaValue);
            return maximum;
        }

        internal override string SourceIn(DefinitionSourceWriter writer) => ForController
            ? "new QuantityDef.RevealedTopMaxManaValue(ForController: true)"
            : "new QuantityDef.RevealedTopMaxManaValue()";
    }
}
