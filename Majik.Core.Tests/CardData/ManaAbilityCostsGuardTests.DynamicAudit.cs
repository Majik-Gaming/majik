using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.CardData;

public sealed partial class ManaAbilityCostsGuardTests
{
    // The step 2 cohort from #4074. These reasons refine the independent scan's
    // findings only for the exact printed key. A changed or fixed line goes
    // through the same discovery and comparison as every other line.
    private static readonly IReadOnlyDictionary<LineKey, string> AuditedGaps = new Dictionary<LineKey, string>
    {
        [new("Baxter Building", "", 2, "{4}, {T}: Add four mana in any combination of colors.")] =
            "splitting four mana among chosen colors",
        [new("Calciform Pools", "", 3, "{1}, Remove X storage counters from this land: Add X mana in any combination of {W} and/or {U}.")] =
            "choosing how many storage counters to remove and splitting the result between white and blue",
        [new("Cascading Cataracts", "", 3, "{5}, {T}: Add five mana in any combination of colors.")] =
            "splitting five mana among chosen colors",
        [new("Crucible of the Spirit Dragon", "", 3, "{T}, Remove X storage counters from this land: Add X mana in any combination of colors. Spend this mana only to cast Dragon spells or activate abilities of Dragons.")] =
            "splitting mana from removed storage counters and limiting its use to Dragon spells and abilities",
        [new("Diamond Lion", "", 1, "{T}, Discard your hand, Sacrifice this creature: Add three mana of any one color. Activate only as an instant.")] =
            "discarding your hand and sacrificing the source at instant timing for three mana of one color",
        [new("Dreadship Reef", "", 3, "{1}, Remove X storage counters from this land: Add X mana in any combination of {U} and/or {B}.")] =
            "choosing how many storage counters to remove and splitting the result between blue and black",
        [new("Evendo, Waking Haven", "", 4, "12+ | {G}, {T}: Add {G} for each creature you control.")] =
            "the station threshold and counting creatures you control",
        [new("Fungal Reaches", "", 3, "{1}, Remove X storage counters from this land: Add X mana in any combination of {R} and/or {G}.")] =
            "choosing how many storage counters to remove and splitting the result between red and green",
        [new("Glittering Stockpile", "", 1, "{T}: Add {R}. Put a stash counter on this artifact.")] =
            "putting a stash counter on the source when it taps for red",
        [new("Glittering Stockpile", "", 2, "{T}, Sacrifice this artifact: Add X mana of any one color, where X is the number of stash counters on this artifact.")] =
            "using the stash counters on the sacrificed source to add mana of one color",
        [new("Great Hall of the Citadel", "", 2, "{1}, {T}: Add two mana in any combination of colors. Spend this mana only to cast legendary spells.")] =
            "choosing two mana in any combination of colors and limiting it to legendary spells",
        [new("Guild Globe", "", 2, "{2}, {T}, Sacrifice this artifact: Add two mana of different colors.")] =
            "paying mana and sacrificing the source to add two mana of different colors",
        [new("Howlsquad Heavy", "", 4, "Max speed — {T}: Add {R} for each Goblin you control.")] =
            "the max speed requirement and counting Goblins you control",
        [new("Interplanar Beacon", "", 3, "{1}, {T}: Add two mana of different colors. Spend this mana only to cast planeswalker spells.")] =
            "choosing two mana of different colors and limiting it to planeswalker spells",
        [new("Loot, the Pathfinder", "", 2, "Exhaust — {G}, {T}: Add three mana of any one color.")] =
            "enforcing the exhaust limit when choosing three mana of one color",
        [new("Mage-Ring Network", "", 3, "{T}, Remove any number of storage counters from this land: Add {C} for each storage counter removed this way.")] =
            "choosing how many storage counters to remove for colorless mana",
        [new("Molten Slagheap", "", 3, "{1}, Remove X storage counters from this land: Add X mana in any combination of {B} and/or {R}.")] =
            "choosing how many storage counters to remove and splitting the result between black and red",
        [new("Oasis Ritualist", "", 2, "{T}, Exert this creature: Add two mana of any one color.")] =
            "exerting the source for two mana of one color",
        [new("Petalmane Baku", "", 2, "{1}, Remove X ki counters from this creature: Add X mana of any one color.")] =
            "choosing how many ki counters to remove for mana of one color",
        [new("Ronin, Shadow Stalker", "", 1, "Pay 2 life: Add two mana of any one color. Spend this mana only to cast Equipment spells or activate equip abilities. Activate only once each turn.")] =
            "paying life once each turn for two mana of one color limited to Equipment spells and equip abilities",
        [new("Saltcrusted Steppe", "", 3, "{1}, Remove X storage counters from this land: Add X mana in any combination of {G} and/or {W}.")] =
            "choosing how many storage counters to remove and splitting the result between green and white",
        [new("Shrine of Boundless Growth", "", 2, "{T}, Sacrifice this artifact: Add {C} for each charge counter on this artifact.")] =
            "counting charge counters on the sacrificed source for colorless mana",
        [new("Slobad, Iron Goblin", "", 1, "{T}, Sacrifice an artifact: Add an amount of {R} equal to the sacrificed artifact's mana value. Spend this mana only to cast artifact spells or activate abilities of artifacts.")] =
            "reading the sacrificed artifact's mana value and limiting the mana to artifact spells and abilities",
        [new("Springjack Pasture", "", 3, "{T}, Sacrifice X Goats: Add X mana of any one color. You gain X life.")] =
            "choosing how many Goats to sacrifice for mana of one color and the same amount of life",
        [new("The Eternity Elevator", "", 3, "20+ | {T}: Add X mana of any one color, where X is the number of charge counters on The Eternity Elevator.")] =
            "the station threshold and choosing one color for mana equal to the charge counters",
        [new("Thornvault Forager", "", 2, "{T}, Forage: Add two mana in any combination of colors.")] =
            "paying the forage cost to add two mana in any combination of colors",
        [new("Throne of Makindi", "", 3, "{T}, Remove a charge counter from this land: Add two mana of any one color. Spend this mana only to cast kicked spells.")] =
            "removing a charge counter for two mana of one color limited to kicked spells",
        [new("Uthros, Titanic Godcore", "", 4, "12+ | {U}, {T}: Add {U} for each artifact you control.")] =
            "the station threshold and counting artifacts you control",
        [new("Verdant Eidolon", "", 1, "{G}, Sacrifice this creature: Add three mana of any one color.")] =
            "paying green mana and sacrificing the source for three mana of one color",
        [new("Vivi Ornitier", "", 1, "{0}: Add X mana in any combination of {U} and/or {R}, where X is Vivi Ornitier's power. Activate only during your turn and only once each turn.")] =
            "splitting mana based on this creature's power with the once-per-turn and own-turn limits",
        [new("Wizard's Rockets", "", 2, "{X}, {T}, Sacrifice this artifact: Add X mana in any combination of colors.")] =
            "using the amount paid before sacrificing the source to choose a combination of colors",
    };

    // The live proofs in Api.Tests cover these exact lines. The inventory
    // still requires a corresponding deck-built binding and consumes it once.
    private static ManaReadFrom? ProvedCountRead(string? card, PrintedLine line) =>
        (card, line.Face, line.Number, line.Text) switch
        {
            ("Cabal Coffers" or "Magus of the Coffers", null, 1, "{2}, {T}: Add {B} for each Swamp you control.") => ManaReadFrom.Battlefield,
            ("Cabal Stronghold", null, 2, "{3}, {T}: Add {B} for each basic Swamp you control.") => ManaReadFrom.Battlefield,
            ("Crypt of Agadeem", null, 3, "{2}, {T}: Add {B} for each black creature card in your graveyard.") => ManaReadFrom.Graveyard,
            _ => null,
        };

    private static bool IsProvedTwoManaSplit(string? card, PrintedLine line) => card switch
    {
        "Terrarion" => line is
            { Face: null, Number: 2, Text: "{2}, {T}, Sacrifice this artifact: Add two mana in any combination of colors." },
        "Orb of Dragonkind" => line is
            { Face: null, Number: 1, Text: "{1}, {T}: Add two mana in any combination of colors. Spend this mana only to cast Dragon spells or activate abilities of Dragons." },
        _ => false,
    };

    private static readonly ManaCost[] TwoManaOfAnyColors = "WUBRG"
        .SelectMany((first, i) => "WUBRG".Skip(i).Select(second => ManaCost.Parse(new string([first, second]))))
        .ToArray();

    private static readonly SacrificeForManaFamily SacrificeForMana = new();

    private static bool IsProvedSelfSacrifice(string? card, PrintedLine line)
    {
        if (card == "Lotus Bloom" && line is
            { Face: null, Number: 2, Text: "{T}, Sacrifice this artifact: Add three mana of any one color." }) return true;

        // A typed self-sacrifice frame installs the cost itself (CR 605.3b).
        // The inventory still checks the actual bound ability and its exact output.
        return card is not null && EmbeddedCardRepository.Shared.GetByName(card) is { } row
            && SacrificeForMana.Read(row, line) is { } reading
            && SacrificeForMana.Define(reading) is [TapManaDef frame]
            && NamedCardFactory.DeclaredDefinitionOf(card)?.Faces[0].Abilities.Contains(frame) == true;
    }

}
