using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Costs;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Toxic Deluge (Commander 2013, {2}{B}).
///
/// Sorcery. Oracle text (Scryfall):
///   "As an additional cost to cast this spell, pay X life.
///    All creatures get -X/-X until end of turn."
///
/// ## Implementation
///
/// <see cref="Definition"/> is the live cast path. X is announced with the
/// cast (CR 601.2b) and paid as life with the spell's costs by
/// <see cref="PayXLifeAdditionalCost"/> (CR 601.2f, 601.2h, 119.4: a caster
/// with less than X life can't cast it with that X). X is not paid as mana
/// (<see cref="Majik.Core.Game.SpellDefinition.XInManaCost"/> is false). The
/// sweep is one <see cref="EffectDef"/> record: it resolves (layer 7c,
/// CR 613.4, until cleanup, CR 514.2) and the bot reads it to choose X. A
/// creature left with 0 toughness dies to the state-based action
/// (CR 704.5f), indestructible or not. The other cards of the class are
/// served by <see cref="PayXLifeSpellsFactory"/>.
///
/// CR rule references: 107.1b (X in costs / effects), 109.5 (symmetric
/// sweep), 117.5 (mana cost), 119.4 (paying life), 514.2 (EOT cleanup),
/// 601.2f (additional costs at cast time), 613.4 (continuous-effects
/// layer 7c), 704.5f (toughness 0 creature-death SBA).
/// </summary>
[CardName("Toxic Deluge")]
public static class ToxicDelugeFactory
{
    public const string CardName = "Toxic Deluge";
    public const string PrintedManaCost = "{2}{B}";

    // "All creatures get -X/-X until end of turn."
    private static readonly SpellDef Sweep = new(default, new EffectDef.ModifyPt(
        new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature))),
        new QuantityDef.Negated(QuantityDef.AnnouncedX), new QuantityDef.Negated(QuantityDef.AnnouncedX),
        Majik.Core.Layers.DurationDef.UntilEndOfTurn));

    /// <summary>
    /// The live cast path's definition (<see cref="NamedSpellDefinitions"/>).
    /// CR 601.2b / 601.2f / 119.4 — X is announced with the cast and paid as
    /// life with the spell's costs (<see cref="PayXLifeAdditionalCost"/>), not
    /// as mana; the sweep reads the same X.
    /// </summary>
    public static Majik.Core.Game.SpellDefinition Definition(Majik.Core.CardData.SpellTemplates.SpellBindContext ctx) =>
        Sweep.ToSpellDefinition(ctx.Card, CardName, PrintedManaCost, builtFor: ctx.Caster) with
        {
            HasVariableX = true,
            XInManaCost = false,
            AdditionalCosts = new IAdditionalCost[] { new PayXLifeAdditionalCost() },
        };

    public static Sorcery Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Sorcery(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);
        return card;
    }
}
