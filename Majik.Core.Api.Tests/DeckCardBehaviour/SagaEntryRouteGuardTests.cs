using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Effects;
using Majik.Core.Services;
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
        ["FetchLandCycleFactory"] = "fetches lands only",
        ["GreenSunsZenithFactory"] = "the fallback with no zone service, outside any game",
        ["MatterReshaperFactory"] = "the fallback with no zone service, outside any game",
        ["SneakAttackFactory"] = "the fallback with no zone service, outside any game",
        ["VeteranExplorerFactory"] = "moves basic lands only",
        ["WhirOfInventionFactory"] = "the fallback with no zone service, outside any game",
    };

    /// <summary>Playable cards whose text reaches a noncreature enchantment, each with the game that shows
    /// its route asks for the chapter.</summary>
    private static readonly IReadOnlyDictionary<string, string> AwaitedRoutes = new Dictionary<string, string>
    {
        ["Broodcaller Scourge"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Chaos Warp"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Kodama of the East Tree"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Matter Reshaper"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Sheltered by Ghosts"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
        ["Tameshi, Reality Architect"] = nameof(ReadAheadEntryInAGameTests.ASagaPutInByARouteAsksForItsChapter),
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
        var planted = Ratchet.Working.Read(Sites)
            + "X.1\t#5518\tExisting zone move (Majik.Core/CardData/Factories/GrizzlyBearsFactory.cs)\n"
            + "Y.1\t#5518\tExisting zone move (Majik.Core/CardData/Factories/ReanimateFactory.cs)\n";

        PlayableSyncMovers(planted).Except(HarmlessSites.Keys).Should().Equal(["GrizzlyBearsFactory"],
            "Reanimate is not playable");
    }

    [Fact]
    public void EveryPlayableRouteThatReachesANoncreatureEnchantmentIsProved()
    {
        var repo = EmbeddedCardRepository.Shared;
        var names = repo.Search(null, false, int.MaxValue).Where(c => Reaches(c.OracleText)).Select(c => c.Name).ToArray();
        var refused = CardPlayability.RefusedIn(names, repo).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        var playable = names.Where(n => !refused.Contains(n)).Order(StringComparer.Ordinal).ToArray();
        output.WriteLine(string.Join("; ", playable));

        playable.Should().BeEquivalentTo(AwaitedRoutes.Keys,
            "a new route needs a real game showing that it asks for the chapter (CR 702.155)");
    }

    [Theory]
    [InlineData("Put a permanent card from your hand onto the battlefield.", true)]
    [InlineData("Return target enchantment card from your graveyard to the battlefield.", true)]
    [InlineData("Create a token that's a copy of target nonland permanent.", true)]
    [InlineData("Exile target permanent until this enchantment leaves the battlefield.", true)]
    [InlineData("Exile target permanent, then return that card to the battlefield.", true)]
    [InlineData("Return all cards exiled with this to the battlefield.", true)]
    [InlineData("Put a creature card from your hand onto the battlefield.", false)]
    [InlineData("Search your library for a land card, put it onto the battlefield, then shuffle.", false)]
    [InlineData("Destroy target permanent.", false)]
    [InlineData("Return this card from your graveyard to the battlefield.", false)]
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

    private static IReadOnlyList<string> PlayableSyncMovers(string table)
    {
        var factories = typeof(EmbeddedCardRepository).Assembly.GetTypes()
            .ToLookup(t => t.Name, t => t.GetCustomAttributes<CardNameAttribute>().Select(a => a.Name).ToArray());
        return Ratchet.Rows(table)
            .Where(r => r[1] is "#5517" or "#5518")
            .Select(r => FactoryFile().Match(r[2]))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .Where(type =>
            {
                var cards = factories[type].SelectMany(c => c).ToArray();
                return CardPlayability.RefusedIn(cards, EmbeddedCardRepository.Shared).Count < cards.Length;
            })
            .ToList();
    }

    /// <summary>Whether a sentence of <paramref name="text"/> can put onto the battlefield, or copy there,
    /// an object that may be a noncreature enchantment.</summary>
    private static bool Reaches(string? text) => text is not null
        && Sentence().Split(Reminder().Replace(text, ""))
            .Any(s => Enters().IsMatch(s) && AnyEnchantment().IsMatch(s));

    [GeneratedRegex(@"Factories/(\w+)\.cs\)")]
    private static partial Regex FactoryFile();

    [GeneratedRegex(@"\([^()]*\)")]
    private static partial Regex Reminder();

    [GeneratedRegex(@"(?<=\.)\s+|\n")]
    private static partial Regex Sentence();

    [GeneratedRegex(@"(on)?to the battlefield|leaves the battlefield|cop(y|ies) of|as a copy", RegexOptions.IgnoreCase)]
    private static partial Regex Enters();

    [GeneratedRegex(@"\b(permanent cards?|enchantment (cards?|permanent)|artifact or enchantment|nonland (permanent|card)|target permanent|permanent you|cards exiled)\b|\bcopy of (target |that |a )?(permanent|enchantment)",
        RegexOptions.IgnoreCase)]
    private static partial Regex AnyEnchantment();
}
