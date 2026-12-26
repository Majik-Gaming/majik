using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Named games for standalone Toxic N (CR 702.164).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(ToxicFamily))]
[PlaysFamily("toxic")]
public sealed partial class ToxicLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new ToxicLinesInAGameTests().EveryClaimedCreatureGivesItsPrintedNumberOfPoisonWithItsCombatDamage(name));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private static WholeLineFamily Family => FamilyRegistry.LineFamily("toxic");

    // The number each card prints, typed from the card and not from the reader.
    private static readonly (string Card, int Toxic)[] NamedCards =
    [
        ("Bilious Skulldweller", 1), ("Blightbelly Rat", 1), ("Branchblight Stalker", 2), ("Flensing Raptor", 1),
        ("Ichorspit Basilisk", 1), ("Jawbone Duelist", 1), ("Myr Convert", 1), ("Paladin of Predation", 6),
        ("Pestilent Syphoner", 1), ("Sheoldred's Headcleaver", 2), ("Tyrranax Atrocity", 3),
    ];

    public static TheoryData<string> Cards() => Family.Cards();

    public static TheoryData<string, int> Named()
    {
        var data = new TheoryData<string, int>();
        foreach (var (card, toxic) in NamedCards) data.Add(card, toxic);
        return data;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimedCreatureGivesItsPrintedNumberOfPoisonWithItsCombatDamage(string name)
    {
        var line = Regex.Match(EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!, @"^Toxic (\d+)", RegexOptions.Multiline);
        await Hits(name, int.Parse(line.Groups[1].Value, CultureInfo.InvariantCulture));
    }

    [Theory]
    [MemberData(nameof(Named))]
    public async Task EachNamedCardPoisonsByItsPrintedNumber(string name, int toxic)
    {
        Family.LinesOf(name).Should().ContainSingle();
        await Hits(name, toxic);
    }

    /// <summary>The controls: no toxic gives no poison, and infect's poison is the damage itself (CR 702.90b).</summary>
    [Fact]
    public async Task OrdinaryDamageGivesNoPoisonAndInfectPoisonsByTheDamage()
    {
        using var plain = NewGame();
        var bears = (Permanent)plain.Place(plain.Alice, "Grizzly Bears");
        await KeywordLines.Fight(plain, plain.Alice, [bears]);
        (plain.Bob.LifeTotal, plain.Bob.PoisonCounters).Should().Be((18, 0));

        using var infect = NewGame();
        var elf = (Permanent)infect.Place(infect.Alice, "Glistener Elf");
        await KeywordLines.Fight(infect, infect.Alice, [elf]);
        (infect.Bob.LifeTotal, infect.Bob.PoisonCounters).Should().Be((20, 1));
    }

    /// <summary>CR 510.4, 702.4b, 702.164c: each of the two damage steps gives the number once.</summary>
    [Fact]
    public async Task JawboneDuelistPoisonsInBothDamageSteps()
    {
        using var game = NewGame();
        var duelist = (Permanent)game.Place(game.Alice, "Jawbone Duelist");
        var seen = new List<(bool First, int Poison)>();
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(e =>
        {
            if (e.Source == duelist) seen.Add((e.IsFirstStrike, game.Bob.PoisonCounters));
        });

        await KeywordLines.Fight(game, game.Alice, [duelist]);

        seen.Should().Equal((true, 1), (false, 2));
        (game.Bob.LifeTotal, game.Bob.PoisonCounters).Should().Be((18, 2));
    }

    /// <summary>CR 601.2c, 608.2b: "another target creature you control with toxic" offers only that.</summary>
    [Fact]
    public async Task FlensingRaptorTargetsOnlyAnotherCreatureOfItsControllerWithToxic()
    {
        using var game = NewGame();
        var toxic = (Permanent)game.Place(game.Alice, "Branchblight Stalker");
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Glistener Elf");
        game.Place(game.Bob, "Pestilent Syphoner");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([toxic]);

        var offered = await KeywordLines.TargetsOffered(game, async () =>
        {
            await game.EnterAsync(game.Alice, "Flensing Raptor");
            await game.ResolveAsync();
            return true;
        });

        offered.Should().BeEquivalentTo(new object[] { toxic });
        game.Services.Effects.Compute((Creature)toxic).Power.Should().Be(4);
        CombatAbilities.HasFlying(toxic).Should().BeTrue();
        CombatAbilities.GetToxic(toxic).Should().Be(2, "the pump and flying change no toxic value");
    }

    /// <summary>The same target rule with the Raptor alone: it has toxic and is not "another" creature.</summary>
    [Fact]
    public async Task FlensingRaptorDoesNotTargetItself()
    {
        using var game = NewGame();
        game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);

        var raptor = (Permanent)await game.EnterAsync(game.Alice, "Flensing Raptor");
        await game.ResolveAsync();

        game.Services.Effects.Compute((Creature)raptor).Power.Should().Be(2);
    }

    /// <summary>CR 113.7a, 608.2b: the trigger resolves without its source, and does nothing for a target that has
    /// lost toxic since it was chosen.</summary>
    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 3)]
    public async Task FlensingRaptorsTriggerChecksItsTargetAndNotItsSource(bool sourceLeaves, int power)
    {
        using var game = NewGame();
        var toxic = (Permanent)game.Place(game.Alice, "Branchblight Stalker");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([toxic]);
        var raptor = (Permanent)await game.EnterAsync(game.Alice, "Flensing Raptor");
        using (game.Game.EnterScope())
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        game.Services.Stack.Count.Should().Be(1);

        if (sourceLeaves) ScenarioKit.Leave(game, raptor);
        else game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(toxic, "Toxic"));
        await game.ResolveAsync();

        game.Services.Effects.Compute((Creature)toxic).Power.Should().Be(power);
        CombatAbilities.HasFlying(toxic).Should().Be(sourceLeaves);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CompleteCardsPassThePlayerDeckGate(int seats)
    {
        // Blightbelly Rat's toxic is proved here; its dies trigger is not built (#5391).
        var admitted = NamedCards.Select(a => a.Card).Where(card => card != "Blightbelly Rat").ToArray();
        Family.PlayedCards().Should().Contain(admitted);
        var deck = admitted.Select(name => new DeckListEntry(name, 1))
            .Append(new DeckListEntry("Swamp", 60 - admitted.Length)).ToArray();
        DeckCheck.Problems(deck, [], GameFormat.Modern, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
    }

    // Poison is read as the damage is dealt: a card's own trigger (proliferate) can add to it afterwards.
    private static async Task Hits(string name, int toxic)
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, name);
        var seen = new List<(int Amount, int Poison, int Life)>();
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(e =>
        {
            if (e.Source == source && e.TargetPlayer == game.Bob)
                seen.Add((e.Amount, game.Bob.PoisonCounters, game.Bob.LifeTotal));
        });
        CombatAbilities.GetToxic(source).Should().Be(toxic);
        source.Abilities.OfType<Majik.Core.Abilities.KeywordAbility>()
            .Where(k => k.Keyword.Equals("Toxic", StringComparison.OrdinalIgnoreCase))
            .Should().ContainSingle().Which.Arg.Should().Be(toxic);

        await KeywordLines.Fight(game, game.Alice, [source]);

        seen.Should().NotBeEmpty();
        var dealt = 0;
        for (var i = 0; i < seen.Count; i++)
        {
            seen[i].Amount.Should().BePositive();
            dealt += seen[i].Amount;
            seen[i].Poison.Should().Be(toxic * (i + 1));
            seen[i].Life.Should().Be(20 - dealt);
        }
        source.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static TestGame NewGame(bool threeSeats = false) =>
        new(alice: new(Deck: KeywordLines.Library), bob: new(Deck: KeywordLines.Library),
            carol: threeSeats ? new(Deck: KeywordLines.Library) : null);
}
