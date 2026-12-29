using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>Devoid (CR 702.114), ingest (CR 702.115), and the shared intervening-if entry trigger (CR 603.4).</summary>
[CardName("Dominator Drone")]
public static class DominatorDroneFactory
{
    public const string CardName = "Dominator Drone";
    public const string Slug = "dominator-drone";
    public const int Power = 3;
    public const int Toughness = 2;

    /// <summary>CR 702.114 — Devoid keyword marker string.</summary>
    public const string DevoidKeyword = "Devoid";

    /// <summary>CR 702.115 — Ingest keyword marker string.</summary>
    public const string IngestKeyword = "Ingest";

    private static readonly Lazy<TriggeredAbilityDef> Entry = TriggeredLineFamily.PrintedFrame(CardName, 3);

    public static Creature Create(Player owner)
        => Create(owner, triggers: null);

    /// <summary>Builds the card and registers its triggers when a trigger manager is supplied.</summary>
    public static Creature Create(
        Player owner,
        TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Creature,
        // Eldrazi + Drone subtypes, {2}{B}, 3/2). The JSON carries no
        // abilities — Devoid / Ingest / the ETB drain are layered on below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        // CR 702.114 — Devoid. Stamp IsDevoid so CardColors.GetColors returns
        // empty regardless of the {B} pip; attach the KeywordAbility marker
        // for ability-scan discoverability. Same shape as Ruination Guide.
        card.SetDevoid(true);
        card.AddAbility(new KeywordAbility(DevoidKeyword, card, owner));

        // CR 702.115 — Ingest marker for ability-scan discoverability. The
        // trigger it stands for is added below.
        card.AddAbility(new KeywordAbility(IngestKeyword, card, owner));

        // CR 702.115a — ingest, the one trigger the keyword stands for (#5983).
        var ingestTrigger = KeywordTriggers.Build(IngestKeyword, card, owner);
        card.AddAbility(ingestTrigger);
        triggers?.RegisterTriggeredAbility(ingestTrigger);

        var etbTrigger = Entry.Value.Build(card, owner);
        card.AddAbility(etbTrigger);
        triggers?.RegisterTriggeredAbility(etbTrigger);

        return card;
    }
}
