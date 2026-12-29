using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Named games for standalone Wither (CR 702.80 and 120.3).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(WitherFamily))]
[PlaysFamily("wither")]
public sealed partial class WitherLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private static WholeLineFamily Family => FamilyRegistry.LineFamily("wither");

    private static readonly string[] Admissions =
    [
        "Boggart Ram-Gang", "Cinderbones", "Harvest Gwyllion", "Juvenile Gloomwidow", "Kulrath Knight",
        "Oona's Gatewarden", "Rustrazor Butcher", "Scuzzback Scrapper", "Sickle Ripper", "Smoldering Butcher",
        "Twinblade Slasher", "Wildslayer Elves",
    ];

    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new WitherLinesInAGameTests().EveryClaimedCreatureDealsDamageAsCountersAndStillTakesLife(name));

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimedCreatureDealsDamageAsCountersAndStillTakesLife(string name)
    {
        Family.LinesOf(name).Should().ContainSingle();
        var defenderOnly = name == "Oona's Gatewarden";
        if (!defenderOnly)
            await HitsPlayer(name, infect: false);

        // A defender blocks. A flying Wall can block all the other creatures.
        await HitsCreature(name, minusCounters: true, defenderOnly);
    }

    [Fact]
    public async Task OrdinaryDamageMarksCreaturesAndInfectPoisonsPlayers()
    {
        await HitsCreature("Grizzly Bears", minusCounters: false);
        await HitsCreature("Glistener Elf", minusCounters: true);
        await HitsPlayer("Grizzly Bears", infect: false);
        await HitsPlayer("Glistener Elf", infect: true);
    }

    private static async Task HitsPlayer(string name, bool infect)
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, name);
        var combat = await KeywordLines.Fight(game, game.Alice, [source]);
        var dealt = combat.DealtBy(source, game.Bob);
        dealt.Should().BePositive();
        game.Bob.LifeTotal.Should().Be(infect ? 20 : 20 - dealt);
        game.Bob.PoisonCounters.Should().Be(infect ? dealt : 0);
    }

    private static async Task HitsCreature(string name, bool minusCounters, bool defenderOnly = false)
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, name);
        // Air Elemental can be blocked by the Gatewarden and survives its two counters.
        var target = (Permanent)game.Place(game.Bob, defenderOnly ? "Air Elemental" : "Hover Barrier");
        if (defenderOnly)
        {
            var declared = await KeywordLines.Fight(game, game.Alice, [source]);
            declared.Attacked(source).Should().BeFalse();
        }

        var marked = new List<int>();
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(e =>
        {
            if (e.Source == source && e.TargetCard == target)
                marked.Add(target.MarkedDamage);
        });
        var combat = defenderOnly
            ? await KeywordLines.Fight(game, game.Bob, [target], (source, target))
            : await KeywordLines.Fight(game, game.Alice, [source], (target, source));
        combat.Blocked(defenderOnly ? source : target, defenderOnly ? target : source).Should().BeTrue();
        var hit = combat.Damage.Should().ContainSingle(e => e.Source == source && e.TargetCard == target).Subject;
        hit.Amount.Should().BePositive();
        hit.IsFirstStrike.Should().Be(name == "Rustrazor Butcher");
        target.Zone.Should().Be(ZoneType.Battlefield);
        marked.Should().Equal(minusCounters ? 0 : hit.Amount);
        target.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(minusCounters ? hit.Amount : 0);
        game.Bob.PoisonCounters.Should().Be(0);
    }

    [Fact]
    public async Task LifelinkStillGainsLifeFromDamageToACreature()
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Harvest Gwyllion");
        var target = (Permanent)game.Place(game.Bob, "Hover Barrier");
        game.Services.Effects.Register(AbilityEffects.Grant(source, "Lifelink"));
        var combat = await KeywordLines.Fight(game, game.Alice, [source], (target, source));
        var dealt = combat.DealtBy(source, target);
        dealt.Should().BePositive();
        target.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(dealt);
        game.Alice.LifeTotal.Should().Be(20 + dealt);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CompleteCardsPassThePlayerDeckGate(int seats)
    {
        Family.PlayedCards().Should().Contain(Admissions);
        var deck = Admissions.Select(name => new DeckListEntry(name, 1))
            .Append(new DeckListEntry("Swamp", 60 - Admissions.Length)).ToArray();
        DeckCheck.Problems(deck, [], GameFormat.Modern, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
    }

    private static TestGame NewGame(bool threeSeats = false) =>
        new(alice: new(Deck: KeywordLines.Library), bob: new(Deck: KeywordLines.Library),
            carol: threeSeats ? new(Deck: KeywordLines.Library) : null);
}
