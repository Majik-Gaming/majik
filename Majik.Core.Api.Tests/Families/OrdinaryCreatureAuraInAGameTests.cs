using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Deck-built games for generated Auras with an exact enchant creature line and one unconditional
/// static change to the attached creature. Flash Auras are cast during an opponent's upkeep.
/// The static-bonus proof also exercises each partition's mutations.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class OrdinaryCreatureAuraInAGameTests
{
    private const string Flight = "Arcane Flight";
    private const string Grasp = "Mire's Grasp";
    private const string Host = StaticBonusLinesInAGameTests.Host;
    private static readonly EmbeddedCardRepository Repository = EmbeddedCardRepository.Shared;
    private static readonly EnchantCreatureFamily Enchant = new();
    private static readonly StaticKeywordFamily StaticKeyword = new();
    private static readonly StaticBonusFamily Bonus = new();
    private static readonly TriggeredLineFamily Trigger = new();
    private static readonly SuspendKeywordFamily Suspend = new();
    internal static bool Selects(CardEntity card)
    {
        if (!GeneratedCardInventory.Contains(card.Name)) return false;
        var printed = PrintedLines.Of(card);
        var enchantIndex = printed.Count > 1 && printed[1] is { Face: null, Text: "Flash" } ? 2 : 1;
        if (printed.Count <= enchantIndex) return false;
        var bonusIndex = BonusIndex(card, printed, enchantIndex);
        if (printed.Count <= bonusIndex || printed.Count > bonusIndex + 2) return false;
        return printed[enchantIndex] is { Face: null } enchant
            && printed[bonusIndex] is { Face: null } bonus
            && Enchant.Read(card, enchant) is not null
            && Bonus.Read(card, bonus) is { } reading
            && StaticBonusFamily.Parse(reading.Parameters) is { IsGroup: false, Equipment: false, AttachmentPrinted: null } parts
            && !parts.Keywords.Contains("flash")
            && (printed.Count == bonusIndex + 1 || EnchantedCreatureMakesTokens(card, printed[^1])
                || Suspend.Read(card, printed[^1]) is not null && SuspendDefinitionsInAGameTests.Selects(card));
    }

    private static int BonusIndex(CardEntity card, IReadOnlyList<PrintedLine> printed, int enchantIndex)
    {
        var index = enchantIndex + 1;
        while (index < printed.Count && StaticKeyword.Read(card, printed[index]) is not null) index++;
        return index;
    }

    private static bool EnchantedCreatureMakesTokens(CardEntity card, PrintedLine printed) =>
        Trigger.Read(card, printed) is { } read && TriggeredLineFamily.Frame(read) is
        {
            When: TriggerDef.AttachedCreatureHitsAPlayer { Attachment: Attachment.Enchanted },
            Effect: EffectDef.CreateCreatureTokens { Count: QuantityDef.TriggeringCombatDamage },
        };

    private static IEnumerable<CardEntity> Selected() =>
        Repository.Search(null, implementedOnly: false, limit: int.MaxValue).Where(Selects);

    public static TheoryData<string, int> Cards()
    {
        var data = new TheoryData<string, int>();
        foreach (var card in Selected())
        {
            data.Add(card.Name, 2);
            data.Add(card.Name, 4);
        }
        return data;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheOrdinaryCreatureAurasAreAdmitted(int seats)
    {
        var names = Selected().Select(card => card.Name).ToArray();
        Assert.Contains(Flight, names);
        Assert.Contains(Grasp, names);
        Assert.Contains("Buoyancy", names);
        Assert.Contains("Pin to the Earth", names);
        Assert.Contains("Frantic Strength", names);
        Assert.Empty(CardPlayability.RefusedIn(names, Repository, seats));
    }

    [Theory]
    [InlineData("Sheltered by Ghosts")]
    [InlineData("Luminous Bonds")]
    public void TheOrdinaryAuraGamesDoNotClaimDifferentPrintedShapes(string name) =>
        Assert.False(Selects(Repository.GetByName(name)!));

    [Fact]
    public async Task PinToTheEarthNeutralizesAThreatInAFourSeatBotGame()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), carol: new(), dave: new());
        var bot = game.Alice;
        var threat = (Creature)game.Place(game.Players[^1], "Colossal Dreadmaw");
        var aura = (Permanent)game.Place(bot, "Pin to the Earth", ZoneType.Hand);
        game.Place(bot, "Island");
        game.Place(bot, "Island");
        game.SetAgent(bot, BotSeat.Create(bot, "Aura fixture", seed: 62));

        await game.RunTurnAsync(bot);

        Assert.Same(threat, aura.AttachedTo);
        Assert.Equal(0, threat.Power);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task TheDeckBuiltAuraCastsAndChangesOnlyItsCurrentBearer(string name, int seats)
    {
        using var game = NewGame(name, seats);
        var aura = PutInHand(game);
        var bearer = (Permanent)game.Place(game.Players[^1], Host);
        var other = (Permanent)game.Place(game.Alice, Host);
        game.Place(game.Bob, "Forest");
        var row = Repository.GetByName(name)!;
        var printed = PrintedLines.Of(row);
        var flash = printed[1].Text == "Flash";
        var expected = ReadPrintedChange(printed[BonusIndex(row, printed, flash ? 2 : 1)].Text);
        Permanent? bearerAtEntry = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == aura && move.ToZone == ZoneType.Battlefield) bearerAtEntry = aura.AttachedTo as Permanent;
        });

        KeywordLines.Give(game, game.Alice, KeywordLines.Mana(row.ManaCost));
        if (flash)
        {
            game.SetTurn(game.Bob, StepStateType.Upkeep);
            var offered = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
            Assert.Contains(aura.InstanceId, offered.CastableCardIds);
        }
        // CR 303.4a, 702.5a: a creature of either controller can be chosen. The land and players cannot.
        var targets = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, bearer));
        Assert.Equal(2, targets.Count);
        Assert.Contains(bearer, targets);
        Assert.Contains(other, targets);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Equal(ZoneType.Stack, aura.Zone);
        Expect(bearer, default);

        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, aura.Zone);
        Assert.Same(bearer, aura.AttachedTo);
        Assert.Same(bearer, bearerAtEntry);
        Assert.Single(aura.Abilities.OfType<KeywordAbility>(), marker => marker.Keyword == "Enchant creature");
        // CR 508.1c, 509.1b: a "can't" clause is a static ability of its own beside the bonus.
        Assert.Equal(printed.Any(line => line.Text.Contains(" can't ", StringComparison.Ordinal)) ? 2 : 1,
            aura.Abilities.OfType<FrameBuildContext.StaticAbility>().Count());
        Expect(bearer, expected);
        Expect(other, default);

        // CR 303.4f, 707.2: a copy can enter attached to a different creature under a different controller.
        var copy = Assert.Single(TokenFactory.CreateCopies(aura, game.Bob, 1, game.Services.Zones,
            auraEntry: AuraEntry.AttachedTo(other)));
        Assert.Same(game.Bob, copy.Controller);
        Assert.Same(other, copy.AttachedTo);
        Expect(bearer, expected);
        Expect(other, expected);

        ScenarioKit.Leave(game, aura);
        Expect(bearer, default);
        Expect(other, expected);
        ScenarioKit.Leave(game, copy);
        Expect(other, default);
    }

    [Fact]
    public async Task ACreatureThatReturnsCannotReceiveTheAura()
    {
        using var game = NewGame(Flight, 4);
        var source = PutInHand(game);
        var target = (Permanent)game.Place(game.Players[^1], Host);
        var original = target.Ref;
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, source, target));
        ScenarioKit.Leave(game, target, ZoneType.Exile);
        game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield);
        Assert.NotEqual(original, target.Ref);

        // CR 400.7, 608.2b: the only target has changed zones, so the paid spell cannot resolve.
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Null(source.AttachedTo);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Expect(target, default);
    }

    [Theory]
    [InlineData(Grasp, "1B", false)]
    [InlineData("Maggot Therapy", "2B", true)]
    public async Task LethalToughnessPutsTheBearerAndThenTheUnattachedAuraInTheGraveyard(string aura, string mana, bool flash)
    {
        using var game = NewGame(aura, 2);
        var source = PutInHand(game);
        var bearer = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var beside = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var moved = new List<ICard>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Graveyard && (move.Card == bearer || move.Card == source))
                moved.Add(move.Card);
        });
        if (flash) game.SetTurn(game.Bob, StepStateType.Upkeep);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, source, bearer));
        await game.ResolveAsync();

        // CR 704.5f, 704.5m: the creature dies at -1 toughness, then the Aura has no legal attachment.
        Assert.Equal([bearer, source], moved);
        Assert.Equal(ZoneType.Graveyard, bearer.Zone);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Null(source.AttachedTo);
        Assert.Equal(ZoneType.Battlefield, beside.Zone);
        Assert.Equal((2, 2), StaticBonusProof.Stats(beside));
    }

    private static TestGame NewGame(string aura, int seats) =>
        new(alice: new(Deck: [aura]), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);

    private static Permanent PutInHand(TestGame game)
    {
        var aura = (Permanent)Assert.Single(game.Alice.Zones.Library.GetCards());
        Assert.True(CardImplementation.IsPlayable(aura, out var refusal), refusal);
        game.Services.Zones.MoveCard(aura, ZoneType.Library, ZoneType.Hand);
        return aura;
    }

    private readonly record struct PrintedChange(int Power, int Toughness, string[]? Keywords);

    // Use the printed numbers and words as the game assertion, independently of the reader's typed output.
    private static PrintedChange ReadPrintedChange(string text)
    {
        var words = LineText.Bare(text).TrimEnd('.').Replace('−', '-');
        var delta = Regex.Match(words, @"\bgets ([+-]\d+)/([+-]\d+)", RegexOptions.CultureInvariant);
        var keywordStart = words.IndexOf(" has ", StringComparison.Ordinal);
        var keywords = keywordStart < 0 ? [] : words[(keywordStart + " has ".Length)..]
            .Split([", and ", ", ", " and "], StringSplitOptions.None)
            .Select(keyword => keyword.StartsWith("from ", StringComparison.Ordinal) ? $"protection {keyword}" : keyword)
            .Order(StringComparer.Ordinal).ToArray();
        return delta.Success
            ? new(int.Parse(delta.Groups[1].Value, CultureInfo.InvariantCulture),
                int.Parse(delta.Groups[2].Value, CultureInfo.InvariantCulture), keywords)
            : new(0, 0, keywords);
    }

    private static void Expect(Permanent wearer, PrintedChange change)
    {
        Assert.Equal((3 + change.Power, 5 + change.Toughness), StaticBonusProof.Stats(wearer));
        const string protection = "protection from ";
        const string ward = "ward {";
        var keywords = change.Keywords ?? [];
        Assert.Equal(keywords.Where(k => !k.StartsWith(protection, StringComparison.Ordinal))
                .Select(k => k.StartsWith(ward, StringComparison.Ordinal) ? "ward" : k),
            StaticBonusProof.Keywords(wearer));
        // CR 702.16, 702.21a: a protection is its own ability, and a ward has its printed price.
        Assert.Equal(keywords.Where(k => k.StartsWith(protection, StringComparison.Ordinal))
                .Select(k => ProtectionQuality.ParseOne(k[protection.Length..])).OrderBy(quality => quality.ToString(), StringComparer.Ordinal),
            wearer.Abilities.OfType<ProtectionAbility>().SelectMany(a => a.Qualities)
                .OrderBy(quality => quality.ToString(), StringComparer.Ordinal));
        Assert.Equal(keywords.Where(k => k.StartsWith(ward, StringComparison.Ordinal))
                .Select(k => (int?)int.Parse(k[ward.Length..^1], CultureInfo.InvariantCulture)),
            wearer.Abilities.OfType<KeywordAbility>().Where(k => k.Keyword == "Ward").Select(k => k.Arg));
    }
}
