using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Tokens;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// CR 303.4 and 613.1f — Splinter Twin grants the enchanted creature "{T}:
/// Create a token that's a copy of this creature, except it has haste. Exile
/// that token at the beginning of the next end step."
///
/// <para>The grant is a layer 6 effect, so it is no copiable value (CR 707.2):
/// the token has the creature's copiable values and haste, not the ability.
/// The ability's source is the creature, and "you" is who activated it (CR
/// 109.5). The exile is a delayed triggered ability that names every token the
/// ability created (CR 603.7).</para>
/// </summary>
[CardName("Splinter Twin")]
public static class SplinterTwinFactory
{
    public const string CardName = "Splinter Twin";
    public const string Cost = "{2}{R}{R}";

    private const string GrantedText =
        "{T}: Create a token that's a copy of this creature, except it has haste. " +
        "Exile that token at the beginning of the next end step.";

    /// <summary>Printed oracle text. <see cref="AuraEnchantClauseParser"/>
    /// derives the cast-time target predicate from the "Enchant creature"
    /// line.</summary>
    public const string OracleText =
        "Enchant creature\n" +
        "Enchanted creature has \"" + GrantedText + "\"";

    /// <summary>The card as a game builds it: the grant is registered while it
    /// is on the battlefield (CR 611.3a).</summary>
    public static Enchantment Create(CardBuildContext ctx)
    {
        var card = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(card, static source => AbilityEffects.AttachedHas(
            source, GrantedAbility.Activated(GrantedText, static bearer => BuildGrantedAbility(bearer))));
        return card;
    }

    /// <summary>The printed card.</summary>
    public static Enchantment Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var card = new Enchantment(CardName, Cost, subtypes: [CardSubtype.Aura]);
        card.SetOwner(owner);
        card.SetController(owner);
        return card;
    }

    /// <summary>
    /// Build the cast-time <see cref="SpellDefinition"/> for Splinter Twin
    /// — "Enchant creature" → single Creature target. CR 303.4f — Auras
    /// enter the battlefield attached to their target.
    /// </summary>
    public static SpellDefinition BuildSpellDefinition(
        Enchantment aura,
        IEnumerable<Permanent> battlefield)
    {
        ArgumentNullException.ThrowIfNull(aura);
        ArgumentNullException.ThrowIfNull(battlefield);

        return AuraSpellDefinitionBuilder.ForAuraFromOracle(
            aura,
            OracleText,
            battlefield);
    }

    private static ActivatedAbility BuildGrantedAbility(Permanent bearer) => new(
        source: bearer,
        controller: bearer.Controller ?? bearer.Owner!,
        costs: [AdditionalCost.Tap(bearer)],
        effects: [new Effect(GrantedText, static async rc =>
        {
            // CR 113.7a, 608.2h — "this creature" is the one whose ability was
            // activated, read from its last known information if it has left.
            var creature = rc.Source!;
            var you = rc.You(creature); // CR 109.5
            // CR 707.2, 707.9a — a token with every copiable value of the creature, except it has haste.
            var tokens = await TokenFactory.CreateCopiesAsync(
                creature, you, rc, 1, ResolvingGame.Zones(rc, null),
                new CopyExceptions(AddKeywords: ["Haste"]), sourceObject: rc.SourceObject).ConfigureAwait(false);
            // CR 603.7, 603.7d — "that token": every one the ability created, a doubler's included.
            if (ResolvingGame.Triggers(rc, null) is { } triggers)
                MobilizeHelper.ExileAtNextEndStep(creature, you, tokens, triggers);
        })]);
}
