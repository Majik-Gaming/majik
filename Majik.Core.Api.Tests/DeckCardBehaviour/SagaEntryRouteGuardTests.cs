using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// CR 614.12, 702.155. A printed read-ahead Saga asks for its chapter only on an awaited entry, and a
/// synchronous one throws. The ten printed Sagas are noncreature enchantments, so they are admitted while
/// no playable card can put one, or a copy of one, onto the battlefield synchronously. Two checks keep that:
/// the factory sites of <c>awaited-entry-sites.tsv</c> that move an existing card, and the playable cards
/// whose text reaches a noncreature enchantment, which covers shared templates and binders.
/// </summary>
[Trait("Category", "Guard")]
public sealed partial class SagaEntryRouteGuardTests(ITestOutputHelper output)
{
    private const string Sites = "Majik.Core.Analyzers/awaited-entry-sites.tsv";

    /// <summary>Playable factories that keep a synchronous site moving an existing card, and why no
    /// Saga can take it. Token and tapped-entry sites (#5519) make fixed tokens or move lands.</summary>
    private static readonly IReadOnlyDictionary<string, string> HarmlessSites = new Dictionary<string, string>
    {
    };

    /// <summary>Playable cards whose text reaches a noncreature enchantment, each with the game that shows
    /// its route asks for the chapter.</summary>
    private static readonly IReadOnlyDictionary<string, string> AwaitedRoutes = new Dictionary<string, string>
    {
        ["Archon of Falling Stars"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Ghen, Arcanum Weaver"] = nameof(ReadAheadEntryInAGameTests.GhenReturnsASagaAndAsksForItsChapter),
        ["Harnessed Snubhorn"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Silent Sentinel"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Squall, SeeD Mercenary"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Sun Titan"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Redemption Choir"] = nameof(ReadAheadEntryInAGameTests.AConditionedReturnAsksTheSagaForItsChapter),
        ["Renegade Rallier"] = nameof(ReadAheadEntryInAGameTests.AConditionedReturnAsksTheSagaForItsChapter),
        ["Sun-Blessed Healer"] = nameof(ReadAheadEntryInAGameTests.KickedSunBlessedHealer_ReturnsASagaAndAsksForItsChapter),
        ["Broodcaller Scourge"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Chaos Warp"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Clever Impersonator"] = nameof(ReadAheadEntryInAGameTests.ASagaCopiedAsItEnters_AsksForItsChapter),
        ["Copy Enchantment"] = nameof(ReadAheadEntryInAGameTests.ASagaCopiedAsItEnters_AsksForItsChapter),
        ["Dominion Saboteur"] = nameof(ReadAheadEntryInAGameTests.AQualifiedSagaCopy_AsksForItsChapter),
        ["Mirrormade"] = nameof(ReadAheadEntryInAGameTests.ASagaCopiedAsItEnters_AsksForItsChapter),
        ["Sakashima's Protege"] = nameof(ReadAheadEntryInAGameTests.AQualifiedSagaCopy_AsksForItsChapter),
        ["Extravagant Replication"] = nameof(ReadAheadEntryInAGameTests.ASagaCopiedAtUpkeep_AsksForItsChapter),
        ["Faith's Reward"] = nameof(GraveyardReturnReadAheadInAGameTests.AReturningSagaAsksForItsChapter),
        ["Flicker"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Flicker of Fate"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Scrollshift"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        [CopyTriggeringCastInAGameTests.CardName] = nameof(CopyTriggeringCastInAGameTests.ACopiedBlinkAsksForTheSagasReadAheadChapter),
        [DemonstrateInAGameTests.Technique] = nameof(DemonstrateInAGameTests.EachSagaTokenAsksItsControllerForItsOwnReadAheadChapter),
        ["Fractured Identity"] = nameof(CopiesForOtherPlayersInAGameTests.EachSagaCopyAsksItsCreatorForAChapter),
        ["Balance of Terror"] = nameof(BalanceOfTerrorInAGameTests.DelayedReturnAsksAReadAheadSagasOwnerForTheChapter),
        ["Displacer Kitten"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Felidar Guardian"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Flickerwisp"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Ghost of Illyria"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Glimmerpoint Stag"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Mistmeadow Vanisher"] = nameof(BecomesTappedInAGameTests.ADelayedReturnAsksTheSagaOwnerForItsReadAheadChapter),
        ["Temporal Tribulation"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Esika's Chariot"] = nameof(ReadAheadEntryInAGameTests.ATokenCopyOfASaga_AndACopyOfThatToken_EachAskForTheirChapter),
        ["Specimen Collector"] = nameof(ReadAheadEntryInAGameTests.ASagaTokenCopiedWhenSpecimenCollectorDiesAsksForItsChapter),
        ["Sorcerer's Broom"] = nameof(SacrificeTriggerRulesTests.AQueuedBroomThatBecomesASagaCopiesItsReadAheadEntry),
        ["Irenicus's Vile Duplication"] = nameof(Families.TokenCopyOriginalsInAGameTests.AnAnimatedSaga_IsCopiedAsASaga_WhichAsksForItsChapter),
        ["Jurati, Cordial Queen"] = nameof(ReadAheadEntryInAGameTests.ASagaTokenCopiedByACombatHit_AsksForItsChapter),
        ["Oltec Matterweaver"] = nameof(ReadAheadEntryInAGameTests.ASagaTokenCopiedByACreatureCast_AsksForItsChapter),
        ["Miirym, Sentinel Wyrm"] = nameof(ReadAheadEntryInAGameTests.ASagaThatEntersAsADragon_IsCopiedAndAsksForItsChapter),
        ["Kodama of the East Tree"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Matter Reshaper"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Branching Timeline"] = nameof(TopBattlefieldInAGameTests.EachLibraryRouteThatCanFindAReadAheadSagaAsksForItsChapter),
        ["Genesis Ultimatum"] = nameof(TopBattlefieldInAGameTests.EachLibraryRouteThatCanFindAReadAheadSagaAsksForItsChapter),
        ["Genesis Wave"] = nameof(TopBattlefieldInAGameTests.EachLibraryRouteThatCanFindAReadAheadSagaAsksForItsChapter),
        ["Storm the Festival"] = nameof(TopBattlefieldInAGameTests.EachLibraryRouteThatCanFindAReadAheadSagaAsksForItsChapter),
        ["United Battlefront"] = nameof(TopBattlefieldInAGameTests.EachLibraryRouteThatCanFindAReadAheadSagaAsksForItsChapter),
        ["Planar Bridge"] = nameof(QualifiedLibrarySearchGames.ASagaFoundByPlanarBridgeAsksForItsChapter),
        ["Wargate"] = nameof(Families.BoundedSearchInAGameTests.ASagaFoundByAManaValueSearchAsksForItsChapter),
        ["Zur the Enchanter"] = nameof(Families.BoundedSearchInAGameTests.ASagaFoundByAManaValueSearchAsksForItsChapter),
        ["Obzedat's Aid"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Profound Journey"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Rescue Skiff"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Campus Renovation"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Second Sunrise"] = nameof(GraveyardReturnReadAheadInAGameTests.AReturningSagaAsksForItsChapter),
        ["Selvala's Stampede"] = nameof(VoteSpellInAGameTests.AnEnchantmentPutInFromHandMakesItsEntryChoice),
        ["Sheltered by Ghosts"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Tameshi, Reality Architect"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Thran Temporal Gateway"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Wiccan, Rising Magician"] = nameof(ReadAheadEntryInAGameTests.WiccanReturnsTheExiledSagaToItsOwnerAndAsksForItsChapter),
        ["Will of the Temur"] = nameof(ReadAheadEntryInAGameTests.ATokenCopyOfASaga_AndACopyOfThatToken_EachAskForTheirChapter),
        ["Oblivion Ring"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Leonin Relic-Warder"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Worldgorger Dragon"] = nameof(GroupRemovalTriggerCardsInAGameTests.WorldgorgerAsksTheReturningSagasOwnerForAChapter),
    };

    /// <summary>Playable cards the text search names although no Saga can take their route, and why.</summary>
    private static readonly IReadOnlyDictionary<string, string> HarmlessText = new Dictionary<string, string>
    {
        ["Assassin's Trophy"] = "destroys a permanent, but puts only a basic land card onto the battlefield",
        ["Boseiju, Who Endures"] = "destroys an enchantment, but puts only a land card onto the battlefield",
        ["Broken Bond"] = "destroys an enchantment, but puts only a land card onto the battlefield",
        ["Badlands Revival"] = "puts only a creature card onto the battlefield and returns a permanent card to hand",
        ["Pull Through the Weft"] = "puts only land cards onto the battlefield and returns nonland permanent cards to hand",
        ["Kamahl's Druidic Vow"] = "puts only lands and legendary permanents onto the battlefield, and the printed read-ahead Sagas are neither",
        ["Didgeridoo"] = "puts only a Minotaur permanent card, and no Saga is one",
        ["Dragonstorm"] = "puts only a Dragon permanent card, and no read-ahead Saga is one",
        ["Lifespinner"] = "puts only a legendary Spirit permanent card, and no read-ahead Saga is one",
        ["Moggcatcher"] = "puts only a Goblin permanent card, and no read-ahead Saga is one",
        ["Goblin Lackey"] = "puts only a Goblin permanent card from hand, and no read-ahead Saga is one",
        ["Seahunter"] = "puts only a Merfolk permanent card, and no read-ahead Saga is one",
        ["Skyshroud Poacher"] = "puts only an Elf permanent card, and no read-ahead Saga is one",
        ["Amrou Scout"] = "puts only a Rebel permanent card, and no read-ahead Saga is one",
        ["Blightspeaker"] = "puts only a Rebel permanent card, and no read-ahead Saga is one",
        ["Bog Glider"] = "puts only a Mercenary permanent card, and no read-ahead Saga is one",
        ["Cateran Brute"] = "puts only a Mercenary permanent card, and no read-ahead Saga is one",
        ["Cateran Enforcer"] = "puts only a Mercenary permanent card, and no read-ahead Saga is one",
        ["Cateran Kidnappers"] = "puts only a Mercenary permanent card, and no read-ahead Saga is one",
        ["Cateran Overlord"] = "puts only a Mercenary permanent card, and no read-ahead Saga is one",
        ["Cateran Persuader"] = "puts only a Mercenary permanent card, and no read-ahead Saga is one",
        ["Cateran Slaver"] = "puts only a Mercenary permanent card, and no read-ahead Saga is one",
        ["Defiant Falcon"] = "puts only a Rebel permanent card, and no read-ahead Saga is one",
        ["Ramosian Captain"] = "puts only a Rebel permanent card, and no read-ahead Saga is one",
        ["Ramosian Commander"] = "puts only a Rebel permanent card, and no read-ahead Saga is one",
        ["Ramosian Lieutenant"] = "puts only a Rebel permanent card, and no read-ahead Saga is one",
        ["Ramosian Sergeant"] = "puts only a Rebel permanent card, and no read-ahead Saga is one",
        ["Ramosian Sky Marshal"] = "puts only a Rebel permanent card, and no read-ahead Saga is one",
        ["Rathi Assassin"] = "puts only a Mercenary permanent card, and no read-ahead Saga is one",
        ["Rathi Fiend"] = "puts only a Mercenary permanent card, and no read-ahead Saga is one",
        ["Rathi Intimidator"] = "puts only a Mercenary permanent card, and no read-ahead Saga is one",
        ["Impossible Man"] = "becomes a copy of a permanent, so nothing enters and no chapter is asked (CR 707.4)",
        ["Mirage Mirror"] = "becomes a copy of a permanent, so nothing enters and no chapter is asked (CR 707.4)",
        ["Copy Artifact"] = "copies only an artifact, and no read-ahead Saga is one",
        ["Copy Land"] = "copies only a land, and no read-ahead Saga is one",
        ["Mirror-Sigil Sergeant"] = "copies only itself, a creature, and no read-ahead Saga is one",
        ["Faceless Butcher"] = "exiles and returns only a creature, and no read-ahead Saga is one",
        ["Fiend Hunter"] = "exiles and returns only a creature, and no read-ahead Saga is one",
        ["Journey to Nowhere"] = "exiles and returns only a creature, and no read-ahead Saga is one",
        ["Slithery Stalker"] = "exiles and returns only a creature, and no read-ahead Saga is one",
        ["Petradon"] = "exiles and returns only lands, and no read-ahead Saga is one",
        ["Petravark"] = "exiles and returns only a land, and no read-ahead Saga is one",
        ["Skybind"] = "exiles only a nonenchantment permanent, and no Saga is one",
    };

    [Fact]
    public void NoPlayableFactoryMovesAnExistingCardSynchronously()
    {
        var found = PlayableSyncMovers(Ratchet.Working.Read(Sites)!);

        found.Should().BeEquivalentTo(HarmlessSites.Keys,
            "convert a new one to the awaited move (CR 614.12), or say why no Saga can take it");
    }

    [Fact]
    public void APlantedSynchronousSiteOfAPlayableCardIsNamed()
    {
        const string planted =
            "X.1\t#5518\tExisting zone move (Majik.Core/CardData/Factories/PlayableFixture.cs)\n"
            + "Y.1\t#5518\tExisting zone move (Majik.Core/CardData/Factories/RefusedFixture.cs)\n";
        var factories = new[] { (Type: "PlayableFixture", Card: "Grizzly Bears"), (Type: "RefusedFixture", Card: "Reanimate") }
            .ToLookup(entry => entry.Type, entry => entry.Card, StringComparer.Ordinal);

        PlayableSyncMovers(planted, factories).Should().Equal(["PlayableFixture"],
            "Reanimate is not playable");
    }

    [Fact]
    // Building the named cards reports a flashback cost the engine cannot pay; such a card is refused anyway.
    [ExpectsContainedFault]
    public void EveryPlayableRouteThatReachesANoncreatureEnchantmentIsProved()
    {
        var repo = EmbeddedCardRepository.Shared;
        var candidates = repo.Search(null, false, int.MaxValue).Where(c => Texts(c).Any(Reaches)).ToArray();
        var names = candidates.Select(c => c.Name).ToArray();
        var refused = CardPlayability.RefusedIn(names, repo).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        var playable = names.Where(n => !refused.Contains(n)).Order(StringComparer.Ordinal).ToArray();
        output.WriteLine(string.Join("; ", playable));

        var recorded = AwaitedRoutes.Keys.Concat(HarmlessText.Keys).ToHashSet(StringComparer.Ordinal);
        var newRoutes = candidates.Where(row => !refused.Contains(row.Name) && !recorded.Contains(row.Name));
        NamedDeckBuild.Visit(newRoutes, (row, canonical, card, _) =>
        {
            // Both typed exile shapes use the awaited departure batch (CR 610.3, 702.155). Verify every relevant
            // paragraph against the installed frame before using the shared proof.
            var frames = card.Abilities.OfType<TriggeredAbility>()
                .Select(ability => (ability.Program as TriggerProgram.FrameProgram)?.Frame).OfType<TriggeredAbilityDef>();
            var lines = PrintedLines.Of(canonical).Where(line => Reaches(line.Text)).ToArray();
            if (lines.Length > 0 && lines.All(line => WithHeldEntry(canonical, line) is { } read && frames.Any(frame =>
                    frame.When == read.When && frame.Effect == read.Effect && frame.Targets == read.Targets)))
                recorded.Add(row.Name);
        });
        playable.Should().BeEquivalentTo(recorded,
            "a new route needs a real game showing that it asks for the chapter (CR 702.155)");
    }

    private static TriggeredAbilityDef? WithHeldEntry(CardEntity row, PrintedLine line) =>
        new TriggeredLineFamily().Read(row, line) is { } reading
        && TriggeredLineFamily.FrameOn(row, reading) is { } frame
        && frame.Effect is EffectDef.Exile { UntilSourceLeaves: not null }
            or EffectDef.Sequence { Steps: [EffectDef.Exile { UntilSourceLeaves: not null }, EffectDef.GainLife or EffectDef.GainEnergy] }
        ? frame : null;

    /// <summary>A double-faced card has no text of its own: its text is on its faces.</summary>
    [Fact]
    public void TheTextOfADoubleFacedCardIsRead()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Sheoldred // The True Scriptures")!;

        card.OracleText.Should().BeNull();
        Texts(card).Should().Contain(t => t.Contains("transformed", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Put a permanent card from your hand onto the battlefield.", true)]
    [InlineData("Return target enchantment card from your graveyard to the battlefield.", true)]
    [InlineData("Create a token that's a copy of target nonland permanent.", true)]
    [InlineData("Exile target permanent until this enchantment leaves the battlefield.", true)]
    [InlineData("Exile target permanent, then return that card to the battlefield.", true)]
    [InlineData("Return all cards exiled with this to the battlefield.", true)]
    [InlineData("When this creature enters, exile another target permanent. Return that card to the battlefield under its owner's control.", true)]
    [InlineData("Choose up to two target permanent cards in your graveyard. Return them to the battlefield tapped.", true)]
    [InlineData("Destroy all enchantments, then return all cards in your graveyard destroyed this way to the battlefield.", true)]
    [InlineData("Exile any number of nonland permanents you control. Return those cards to the battlefield.", true)]
    [InlineData("Choose target enchantment. Create a token that's a copy of it.", true)]
    [InlineData("Create a token that's a copy of target token you control.", true)]
    [InlineData("Copy target permanent spell you control.", true)]
    [InlineData("Put a creature card from your hand onto the battlefield.", false)]
    [InlineData("Search your library for a land card, put it onto the battlefield, then shuffle.", false)]
    [InlineData("Destroy target permanent.", false)]
    [InlineData("Return this card from your graveyard to the battlefield.", false)]
    [InlineData("Whenever another permanent you control leaves the battlefield, draw a card.", false)]
    [InlineData("Exile target creature. Return that card to the battlefield under its owner's control.", false)]
    public void TheTextPredicateFindsARouteThatReachesANoncreatureEnchantment(string text, bool reaches) =>
        Reaches(text).Should().Be(reaches);

    /// <summary>A route both checks miss fails loudly: no chapter is ever picked for a player.</summary>
    [Fact]
    public void ASynchronousEntryOfAReadAheadSagaStillThrows()
    {
        var table = LiveTable.Create(new Seat(Hand: ["The Elder Dragon War"]), new Seat());
        var war = table.In(table.Alice, ZoneType.Hand, "The Elder Dragon War");

        var enter = () => EntryCounters.Resolve(new ZoneMoveIntent(war, ZoneType.Hand, ZoneType.Battlefield), null);

        enter.Should().Throw<NotSupportedException>().WithMessage("*awaited battlefield entry*");
    }

    private static IReadOnlyList<string> PlayableSyncMovers(string table, ILookup<string, string>? factories = null)
    {
        factories ??= GeneratedCardInventory.HandWrittenTypes
            .SelectMany(t => t.GetCustomAttributes<CardNameAttribute>().Select(a => (Type: t.Name, Card: a.Name)))
            .ToLookup(entry => entry.Type, entry => entry.Card, StringComparer.Ordinal);
        return Ratchet.Rows(table)
            .Where(r => r[1] is "#5517" or "#5518")
            .Select(r => FactoryFile().Match(r[2]))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .Where(type =>
            {
                  var cards = factories[type].ToArray();
                // A file whose cards cannot be told is named, not passed over.
                return cards.Length == 0 || CardPlayability.RefusedIn(cards, EmbeddedCardRepository.Shared).Count < cards.Length;
            })
            .ToList();
    }

    /// <summary>The card's own text and that of each face.</summary>
    private static IEnumerable<string> Texts(CardEntity card) =>
        new[] { card.OracleText }.Concat(card.Print?.Faces.Select(f => f.Printed.OracleText) ?? []).OfType<string>();

    /// <summary>Whether one paragraph of <paramref name="text"/> puts onto the battlefield, or copies, an object
    /// that may be a noncreature enchantment. A paragraph, not a sentence: "Exile target permanent. Return that
    /// card to the battlefield." names the object in one sentence and moves it in the next.</summary>
    private static bool Reaches(string text) =>
        Reminder().Replace(text, "").Split('\n').Any(p => Enters().IsMatch(p) && AnyEnchantment().IsMatch(p));

    [GeneratedRegex(@"Factories/(\w+)\.cs\)")]
    private static partial Regex FactoryFile();

    [GeneratedRegex(@"\([^()]*\)")]
    private static partial Regex Reminder();

    [GeneratedRegex(@"\b(put|return)s?\b(?! this)[^.]*\bto the battlefield|\bonto the battlefield|\buntil\b[^.]*\bleaves the battlefield|\bcop(y|ies) of\b|\bas a copy\b|\bcopy (that|target|it)\b|\bconjure",
        RegexOptions.IgnoreCase)]
    private static partial Regex Enters();

    [GeneratedRegex(@"(?<!\b(this|enchant|creature|artifact) )\b(permanents?|enchantments?|sagas?)\b|\bartifact (and|or|and/or) enchantment|\b(nonland|noncreature|historic) cards?\b|\bcards? exiled\b|\bexiled cards?\b|\bcop(y|ies) of[^.]*\btokens?\b|\bshares? a (card|permanent) type",
        RegexOptions.IgnoreCase)]
    private static partial Regex AnyEnchantment();
}
