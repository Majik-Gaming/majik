using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.EmblemGames;

namespace Majik.Core.Api.Tests;

/// <summary>CR 114 — the emblems of Wrenn and Six (retrace, CR 702.81) and Koth of the Hammer
/// (a granted activated ability) do what they print, from the command zone.</summary>
public class EmblemsInAGameTests
{
    // ── Wrenn and Six: retrace ──────────────────────────────────────────

    [Fact]
    [Validates("Wrenn and Six", 3)]
    public async Task WrennsEmblem_GivesInstantsAndSorceriesInTheGraveyardRetrace()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        await Ultimate(game, game.Alice, "Wrenn and Six", -7);
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(c => c.Name == "Wrenn and Six",
            "the planeswalker is gone; the emblem stays (CR 114.4)");
        game.Alice.Emblems.Should().ContainSingle();

        // Put into the graveyard after the emblem.
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        var spike = game.Place(game.Alice, "Lava Spike", ZoneType.Graveyard);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var forestInGraveyard = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        var theirs = game.Place(game.Bob, "Lightning Bolt", ZoneType.Graveyard);
        game.AddMana(game.Alice, "RR");

        Ways(game, game.Alice, bolt).Should().BeEmpty("there is no land card to discard");

        var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var other = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        Ways(game, game.Alice, bolt).Should().ContainSingle();
        Ways(game, game.Alice, spike).Should().ContainSingle();
        Ways(game, game.Alice, bears).Should().BeEmpty("not an instant or sorcery card");
        Ways(game, game.Alice, forestInGraveyard).Should().BeEmpty();
        var adventurer = game.Place(game.Alice, "Bonecrusher Giant", ZoneType.Graveyard);
        Ways(game, game.Alice, adventurer).Should().BeEmpty("a creature card: its Adventure has no retrace (CR 715.4)");
        Ways(game, game.Alice, theirs).Should().BeEmpty("another player's graveyard");
        game.AddMana(game.Bob, "R");
        Ways(game, game.Bob, theirs).Should().BeEmpty("Bob has no emblem");
        game.Place(game.Bob, "Forest", ZoneType.Hand);
        Ways(game, game.Bob, theirs).Should().BeEmpty("Bob has no emblem");

        (await CastRetrace(game, game.Alice, bolt, game.Bob)).Should().BeTrue();
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(c => c == land || c == other,
            "a land card was discarded as the spell was cast (CR 702.81a)");
        game.Alice.Zones.Hand.GetCards().Count().Should().Be(1);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(17);
        bolt.Zone.Should().Be(ZoneType.Graveyard, "retrace does not exile the card");

        // Cast it again, with the other land.
        (await CastRetrace(game, game.Alice, bolt, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(14);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task WrennsEmblem_RetraceKeepsTimingAndCost()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        await Ultimate(game, game.Alice, "Wrenn and Six", -7);
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        var spike = game.Place(game.Alice, "Lava Spike", ZoneType.Graveyard);
        game.Place(game.Alice, "Forest", ZoneType.Hand);

        Ways(game, game.Alice, bolt).Should().BeEmpty("the mana cost is still paid");

        game.SetTurn(game.Carol);
        game.AddMana(game.Alice, "RR");
        Ways(game, game.Alice, bolt).Should().ContainSingle("an instant, on another player's turn");
        Ways(game, game.Alice, spike).Should().BeEmpty("a sorcery keeps its timing (CR 307.1)");
    }

    [Fact]
    public async Task TwoOfWrennsEmblem_StillCostOneLand()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        await Ultimate(game, game.Alice, "Wrenn and Six", -7);
        await Ultimate(game, game.Alice, "Wrenn and Six", -7);
        game.Alice.Emblems.Should().HaveCount(2);
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.AddMana(game.Alice, "R");

        Ways(game, game.Alice, bolt).Should().ContainSingle();
        (await CastRetrace(game, game.Alice, bolt, game.Bob)).Should().BeTrue();
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle("one land was discarded");
    }

    // ── Koth of the Hammer: Mountains ping ───────────────────────────────

    [Fact]
    [Validates("Koth of the Hammer", 3)]
    public async Task KothsEmblem_GivesEveryMountainYouControlThePing()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var early = game.Place(game.Alice, "Mountain");
        var forest = game.Place(game.Alice, "Forest");
        var theirs = game.Place(game.Bob, "Mountain");
        await Ultimate(game, game.Alice, "Koth of the Hammer", -5);
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(c => c.Name == "Koth of the Hammer");
        var late = game.Place(game.Alice, "Mountain");
        game.Script(game.Alice).QueueYesNo(false);
        var foundry = await game.EnterAsync(game.Alice, "Sacred Foundry");

        Pings(early).Should().ContainSingle();
        Pings(late).Should().ContainSingle("a Mountain that enters later");
        Pings(foundry).Should().ContainSingle("a Sacred Foundry is a Mountain");
        Pings(forest).Should().BeEmpty();
        Pings(theirs).Should().BeEmpty("another player's Mountain");

        (await game.ActivateAsync(game.Alice, Pings(late).Single(), game.Carol)).Should().BeTrue();
        await game.ResolveAsync();
        game.Carol.LifeTotal.Should().Be(19);
        ((Permanent)late).IsTapped.Should().BeTrue("the cost is tapping the land");
    }

    [Fact]
    public async Task TwoOfKothsEmblem_GiveTheAbilityTwice_AndOneTapUsesOne()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var mountain = game.Place(game.Alice, "Mountain");
        await Ultimate(game, game.Alice, "Koth of the Hammer", -5);
        await Ultimate(game, game.Alice, "Koth of the Hammer", -5);

        Pings(mountain).Should().HaveCount(2);
        (await game.ActivateAsync(game.Alice, Pings(mountain)[0], game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.ActivateAsync(game.Alice, Pings(mountain)[1], game.Bob)).Should().BeFalse("it is tapped");
        game.Bob.LifeTotal.Should().Be(19);
    }

    [Fact]
    public async Task KothsEmblem_FollowsTheMountainsControllerAndType()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        await Ultimate(game, game.Alice, "Koth of the Hammer", -5);
        var mountain = (Permanent)game.Place(game.Alice, "Mountain");
        var theirs = (Permanent)game.Place(game.Bob, "Mountain");
        var quarter = (Permanent)game.Place(game.Alice, "Ghost Quarter");
        Pings(quarter).Should().BeEmpty();

        var moon = (Card)await game.EnterAsync(game.Bob, "Blood Moon");
        Pings(quarter).Should().ContainSingle("Blood Moon makes it a Mountain");
        game.Leave(moon, ZoneType.Graveyard);
        Pings(quarter).Should().BeEmpty("it is no longer a Mountain");

        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(mountain, game.Bob));
        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(theirs, game.Alice));
        Pings(mountain).Should().BeEmpty("Bob controls it now");
        Pings(theirs).Should().ContainSingle("Alice controls it now, though Bob owns it");
    }

    // ── Owner and activator ─────────────────────────────────────────────

    [Theory]
    [InlineData("Wrenn and Six", -7)]
    [InlineData("Koth of the Hammer", -5)]
    public async Task TheEmblemIsTheActivatorsEvenOfAStolenPlaneswalker(string name, int cost)
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var walker = (Permanent)await game.EnterAsync(game.Alice, name);
        game.Services.Effects.Register(ControlEffects.Gain(walker, game.Bob));
        var bobs = game.Place(game.Bob, "Mountain");
        var alices = game.Place(game.Alice, "Mountain");
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Graveyard);
        var alicesBolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(game.Bob, "Forest", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        await UseUltimate(game, game.Bob, walker, cost);

        game.Bob.Emblems.Should().ContainSingle();
        game.Alice.Emblems.Should().BeEmpty();
        game.AddMana(game.Bob, "R");
        game.AddMana(game.Alice, "R");
        if (cost == -5)
        {
            Pings(bobs).Should().ContainSingle();
            Pings(alices).Should().BeEmpty();
        }
        else
        {
            Ways(game, game.Bob, bolt).Should().ContainSingle();
            Ways(game, game.Alice, alicesBolt).Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData("Wrenn and Six", -7)]
    [InlineData("Koth of the Hammer", -5)]
    public async Task TheEmblemLeavesWithItsOwner(string name, int cost)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        await Ultimate(game, game.Alice, name, cost);
        var borrowed = (Permanent)game.Place(game.Bob, "Mountain");
        var bobsBolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(game.Bob, "Forest", ZoneType.Hand);
        game.Services.Effects.Register(ControlEffects.Gain(borrowed, game.Alice));
        if (cost == -5) Pings(borrowed).Should().ContainSingle();

        using (game.Game.EnterScope()) game.Game.Leave(game.Alice, LeaveReason.Conceded);

        game.Alice.Emblems.Should().BeEmpty();
        Pings(borrowed).Should().BeEmpty("the emblem left with Alice (CR 800.4a)");
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "R");
        Ways(game, game.Bob, bobsBolt).Should().BeEmpty();
    }

    // ── The bot ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Koth of the Hammer", -5)]
    [InlineData("Wrenn and Six", -7)]
    public async Task TheBotUsesTheEmblemAndItsTurnEnds(string name, int cost)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        await Ultimate(game, game.Alice, name, cost);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        if (cost == -7)
        {
            game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
            game.Place(game.Alice, "Forest", ZoneType.Hand);
            game.Place(game.Alice, "Forest", ZoneType.Hand);
        }
        foreach (var player in game.Players)
            for (var i = 0; i < 5; i++) game.Place(player, "Forest", ZoneType.Library);
        game.Bob.LoseLife(17);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("BorosLandDestruction", PrioritySearchEnabled: false)));

        await game.RunTurnAsync(game.Alice);

        game.Bob.LifeTotal.Should().BeLessThanOrEqualTo(0, "the bot used the emblem on an opponent at 3 life");
    }

    [Fact]
    public async Task ACopyOfTheGameHasTheEmblems()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        await Ultimate(game, game.Alice, "Wrenn and Six", -7);
        await Ultimate(game, game.Alice, "Koth of the Hammer", -5);
        var mountain = game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.AddMana(game.Alice, "R");

        var copy = Majik.Core.Simulation.GameStateCloner.Clone(game.Players);
        var alice = copy.PlayerMap[game.Alice];

        alice.Emblems.Should().HaveCount(2);
        using var scope = alice.Game!.EnterScope();
        Pings(alice.Zones.Battlefield.GetCards().Single(c => c.InstanceId == mountain.InstanceId)).Should().ContainSingle();
    }
}

/// <summary>#354494280 — a card that prints an emblem makes one with an ability or an effect.</summary>
[Trait("Category", "Guard")]
public class EmblemsAreNotEmptyGuardTests
{
    /// <summary>Every card with its own rules that makes an emblem, and the loyalty cost that makes it
    /// (null: the back face of a card that transforms; proved by that card's own tests).</summary>
    private static readonly IReadOnlyDictionary<string, int?> Makers = new Dictionary<string, int?>
    {
        ["Chandra, Torch of Defiance"] = -7,
        ["Kaito, Bane of Nightmares"] = +1,
        ["Koth of the Hammer"] = -5,
        ["Liliana, the Last Hope"] = -7,
        ["Tamiyo, Inquisitive Student // Tamiyo, Seasoned Scholar"] = null,
        ["Teferi, Hero of Dominaria"] = -8,
        ["Vivien Reid"] = -8,
        ["Wrenn and Realmbreaker"] = -7,
        ["Wrenn and Seven"] = -8,
        ["Wrenn and Six"] = -7,
    };

    /// <summary>Emblems known to be empty, on a card no player may cast. Only falls.</summary>
    private static readonly string[] KnownEmpty = ["Vivien Reid", "Wrenn and Realmbreaker"];

    private static IEnumerable<string> PrintingAnEmblem() =>
        EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => new[] { row.OracleText }.Concat(row.Faces.Select(f => f.OracleText))
                .Any(t => t?.Contains("an emblem", StringComparison.OrdinalIgnoreCase) == true))
            .Select(row => row.Name);

    [Fact]
    public void EveryCardThatPrintsAnEmblemAndHasRulesIsListed()
    {
        var running = PrintingAnEmblem()
            .Where(name => EmbeddedCardRepository.HasFactory(name) || CardImplementation.RefusalOf(name) is null);

        running.Should().BeSubsetOf(Makers.Keys, "add a new emblem card to Makers, with the cost that makes it");
        KnownEmpty.Should().OnlyContain(name => CardImplementation.RefusalOf(name) != null,
            "a card with an empty emblem is not playable");
    }

    public static TheoryData<string, int> WithACost()
    {
        var data = new TheoryData<string, int>();
        foreach (var (name, cost) in Makers)
            if (cost is { } c && !KnownEmpty.Contains(name)) data.Add(name, c);
        return data;
    }

    [Theory]
    [MemberData(nameof(WithACost))]
    public async Task TheEmblemHasAnAbilityOrAnEffect(string name, int cost)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        await Ultimate(game, game.Alice, name, cost);

        var emblem = game.Alice.Emblems.Should().ContainSingle().Subject;
        (emblem.Abilities.Count + emblem.Effects.Count > 0 || game.Alice.HasNoMaximumHandSizeForRestOfGame)
            .Should().BeTrue($"{name}'s emblem does nothing");
    }
}

internal static class EmblemGames
{
    /// <summary>Puts <paramref name="name"/> onto the battlefield with loyalty to spare, then uses the ability
    /// that makes the emblem. A second one is another legendary permanent, so the first has left by then.</summary>
    public static async Task Ultimate(TestGame game, Player player, string name, int cost)
    {
        var walker = (Permanent)await game.EnterAsync(player, name);
        await UseUltimate(game, player, walker, cost);
    }

    public static async Task UseUltimate(TestGame game, Player player, Permanent walker, int cost)
    {
        var loyalty = walker.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == cost);
        var printed = ((Planeswalker)walker).Loyalty;
        using (game.Game.EnterScope())
        {
            var needed = -cost - printed;
            if (needed > 0) CountersService.Add(walker, CounterType.Loyalty, needed);
        }
        (await game.ActAsync(player, new PriorityAction.ActivateLoyaltyAbility(loyalty, []))).Should().BeTrue();
        await game.ResolveAsync();
    }

    public const string Ping = "{T}: This land deals 1 damage to any target.";

    public static IReadOnlyList<IActivatedAbility> Pings(ICard land) =>
        ((Card)land).Abilities.OfType<IActivatedAbility>()
            .Where(a => a is ActivatedAbility { Label: Ping })
            .ToList();

    public static IReadOnlyList<Majik.Core.Api.Dtos.CastOptionDto> Ways(TestGame game, Player player, ICard card)
    {
        using var scope = game.Game.EnterScope();
        return PriorityLegalActions.Build(game.Context(player)).CastOptions?
            .Where(o => o.CardInstanceId == card.InstanceId).ToList() ?? [];
    }

    public static async Task<bool> CastRetrace(TestGame game, Player player, ICard card, object target)
    {
        CastOption option;
        using (game.Game.EnterScope())
            option = CastOptions.Candidates(player, game.Context(player))
                .Single(o => o.Card == card && o.Zone == ZoneType.Graveyard);
        game.Script(player).QueueTargets([target]);
        return await game.ActAsync(player, new PriorityAction.CastSpell(card, [], AlternativeCost: option.Alternative));
    }
}
