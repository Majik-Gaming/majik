using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Builds Ignoble Hierarch with the shared exalted trigger (CR 702.83)
/// and its three mana abilities (CR 605.1).
/// </summary>
[CardName("Ignoble Hierarch")]
public static class IgnobleHierarchFactory
{
    public const string CardName = "Ignoble Hierarch";
    public const string PrintedManaCost = "{G}";
    public const int Power = 0;
    public const int Toughness = 1;

    public static Creature Create(Player owner) => Create(owner, triggers: null);

    public static Creature Create(Player owner, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Goblin, CardSubtype.Shaman });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.83 — Exalted keyword marker so data-side tools see it.
        card.AddAbility(new KeywordAbility("Exalted", card, owner));

        // CR 605.1 — Three mana abilities (no stack). Each taps Ignoble
        // Hierarch via the Permanent.Tap() path inside ManaAbility.Activate();
        // the canActivateCheck gates on !IsTapped so duplicate activations
        // are prevented. Mirrors Noble Hierarch's multi-colour pattern.

        // {T}: Add {B}
        card.AddAbility(new ManaAbility(
            source: card,
            controller: owner,
            manaGenerated: ManaCost.Parse("{B}"),
            canActivateCheck: ManaRead.Cost(() => !abilitySource.IsTapped)));

        // {T}: Add {R}
        card.AddAbility(new ManaAbility(
            source: card,
            controller: owner,
            manaGenerated: ManaCost.Parse("{R}"),
            canActivateCheck: ManaRead.Cost(() => !abilitySource.IsTapped)));

        // {T}: Add {G}
        card.AddAbility(new ManaAbility(
            source: card,
            controller: owner,
            manaGenerated: ManaCost.Parse("{G}"),
            canActivateCheck: ManaRead.Cost(() => !abilitySource.IsTapped)));

        // CR 702.83a — Exalted, built by the one shared builder (#4218):
        // it triggers only when exactly one creature you control is
        // declared as an attacker, and pumps that creature.
        var exaltedTrigger = Exalted.Build(card, owner);

        card.AddAbility(exaltedTrigger);
        triggers?.RegisterTriggeredAbility(exaltedTrigger);

        return card;
    }
}
