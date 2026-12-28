using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 103.6. The opening-hand marker is wired by the legacy Leyline path.
/// The cast trigger uses the shared announced-target predicate and the exact triggering spell
/// (CR 115.9c, 601.2i, 707.10c).</summary>
[CardName("Leyline of Resonance")]
public static class LeylineOfResonanceFactory
{
    public const string CardName = "Leyline of Resonance";
    public const string Slug = "leyline-of-resonance";

    private static readonly TriggeredAbilityDef CastCopy = new(
        new TriggerDef.SpellCast(TriggerPlayer.You,
            new CostSpellFilter.Either(new CostSpellFilter.Type(CardType.Instant), new CostSpellFilter.Type(CardType.Sorcery), UsesAnd: false),
            null, new TriggerDef.SpellCast.AnnouncedTargetTest.Matching(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl,
                null, TriggerDef.SpellCast.TargetCardinality.OnlyASingle, null)),
        new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.MayChooseNew));

    public static Enchantment Create(Player owner) => Create(owner, triggers: null);

    public static Enchantment Create(Player owner, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Enchantment)CardDefinitionFactory.Build(definition, owner);
        card.AddAbility(new KeywordAbility(OpeningHandLeylineAlternativeCost.LeylineKeyword, card, owner));

        var trigger = CastCopy.Build(card, owner);
        card.AddAbility(trigger);
        triggers?.RegisterTriggeredAbility(trigger);
        return card;
    }
}
