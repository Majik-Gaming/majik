using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

/// <summary>Improvise (CR 702.127), ward (CR 702.21) and the printed artifact entry frame (CR 603.6a).</summary>
[CardName("Kappa Cannoneer")]
public static class KappaCannoneerFactory
{
    public const string CardName = "Kappa Cannoneer";
    public const string PrintedManaCost = "{5}{U}";
    public const int Power = 4;
    public const int Toughness = 4;

    /// <summary>CR 702.21 — printed Ward cost: {4}.</summary>
    public const string WardCost = "{4}";

    /// <summary>
    /// CR 702.127 — build the Improvise additional cost for this Kappa
    /// Cannoneer spell with the caller-selected untapped artifacts. The
    /// caller threads the returned cost through
    /// <see cref="Majik.Core.Game.SpellCastFlow.CastAsync"/>'s
    /// <c>additionalCosts</c> parameter; the cast flow taps the chosen
    /// artifacts and folds {1} of generic reduction per tap into the mana
    /// payment (coloured pips preserved per CR 702.127). Tests + bots
    /// pre-select the artifact list, mirroring the deferred agent prompt
    /// pattern used for <see cref="DelveCost"/>.
    /// </summary>
    public static ImproviseAdditionalCost BuildAdditionalCost(
        ICard card, IReadOnlyList<Permanent> tappedArtifacts) =>
        new(card, tappedArtifacts);

    public static WardEffect BuildWardEffect(Creature card) => new(card, ManaCost.Parse(WardCost));

    private static readonly Lazy<TriggeredAbilityDef> Entry = TriggeredLineFamily.PrintedFrame(CardName, 3);

    public static Creature Create(Player owner) => Create(owner, triggers: null);

    public static Creature Create(Player owner, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Turtle, CardSubtype.Warrior });
        card.AddCardType(CardType.Artifact);
        card.SetOwner(owner);
        card.SetController(owner);
        // KeywordBinder reads Improvise from the printing (CR 702.127).
        card.AddAbility(new KeywordAbility("Ward", card, owner));
        WardTriggerWiring.Attach(BuildWardEffect(card), owner, triggers: triggers);

        var entry = Entry.Value.Build(card, owner);
        card.AddAbility(entry);
        triggers?.RegisterTriggeredAbility(entry);
        return card;
    }
}
