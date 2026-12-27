using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What a copy with a counted size keeps and drops of each kind of creature (CR 604.3, 613.4, 707.2, 707.9).
/// The last seat holds what is copied, and the copy's controller has three differently named lands.</summary>
public sealed class CountedCopyRulingsInAGameTests
{
    private const string CloneMaster = "Colossal Clone Master";

    /// <summary>CR 604.3, 613.6, 707.2: the quoted ability overrides the copied numbers and does not remove them. A copy
    /// that loses its abilities has the size it copied, and so has a copy of it.</summary>
    [Theory]
    [InlineData("Craw Wurm", 6, 4, 2)]
    [InlineData("Craw Wurm", 6, 4, 4)]
    [InlineData("Tarmogoyf", 0, 1, 2)]
    [InlineData("Crackling Drake", 0, 4, 2)]
    public async Task WithoutItsAbilitiesTheCopyHasTheCopiedNumbers(string source, int power, int toughness, int seats)
    {
        using var game = Table(seats, ["Forest", "Forest", "Forest", "Forest"]);
        var master = await Copy(game, Theirs(game, source));
        Size(master).Should().Be((3, 3));
        game.Script(game.Alice).QueueFromPile(_ => master);
        var second = await Cast(game, "Clone", "3U");
        var third = TokenCopy(game, second);
        Size(third).Should().Be((3, 3));

        foreach (var copy in new[] { master, second, third })
        {
            game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(copy));
            Size(copy).Should().Be((power, toughness), copy.IsToken ? "token" : copy.Name);
        }
        game.Services.Effects.ExpireEndOfTurn();
        foreach (var copy in new[] { master, second, third }) Size(copy).Should().Be((3, 3));
    }

    /// <summary>CR 614.12: Dress Down takes the entry ability of what enters under it, so nothing is offered. One that
    /// comes later leaves the copy the numbers it copied.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DressDownStopsTheCopyOrLeavesItTheCopiedNumbers(int seats)
    {
        using var game = Table(seats);
        var copy = await Copy(game, Theirs(game, "Craw Wurm"));
        Size(copy).Should().Be((3, 3));
        game.Place(Last(game), "Dress Down");
        game.CheckStateBasedActions();

        copy.Zone.Should().Be(ZoneType.Battlefield);
        Size(copy).Should().Be((6, 4));

        var asked = false;
        game.Script(game.Alice).QueueFromPile(offered => { asked = true; return offered[0]; });
        (await Cast(game, CloneMaster, "5U")).Zone.Should().Be(ZoneType.Graveyard);
        asked.Should().BeFalse();
    }

    /// <summary>CR 707.9d: only the ability that defines the size goes.</summary>
    [Theory]
    [InlineData("Nightmare", 2)]
    [InlineData("Crackling Drake", 4)]
    public async Task OtherAbilitiesOfACreatureThatDefinesItsOwnSizeStay(string name, int seats)
    {
        using var game = Table(seats, ["Forest", "Forest"]);
        Theirs(game, "Swamp");
        var source = Theirs(game, name);
        var hand = game.Alice.Zones.Hand.GetCards().Count();

        var copy = await Copy(game, source);

        Size(copy).Should().Be((3, 3));
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();
        game.Alice.Zones.Hand.GetCards().Count().Should().Be(name == "Crackling Drake" ? hand + 1 : hand);
    }

    /// <summary>CR 711.2a, 613.4b, 604.3a: a level's size is no characteristic-defining ability, so it is copied and set later.</summary>
    [Fact]
    public async Task ALevelSizeIsCopiedAndAppliesAboveTheCount()
    {
        using var game = Table(2);
        var source = Theirs(game, "Joraga Treespeaker");
        source.Counters.Add(CounterType.Level, 1);

        var copy = await Copy(game, source);
        Size(copy).Should().Be((3, 3), "the level counter is not copied");
        copy.Counters.Add(CounterType.Level, 1);
        Size(copy).Should().Be((1, 2));
        copy.Counters.Add(CounterType.Level, 4);
        Size(copy).Should().Be((1, 4));
    }

    [Fact]
    public async Task AFaceDownCreatureGivesANamelessCreatureWithTheCount()
    {
        using var game = Table(2);
        var hidden = Theirs(game, "Craw Wurm");
        hidden.MarkFaceDown();

        var copy = await Copy(game, hidden);

        game.Services.Effects.Compute(copy).Name.Should().BeEmpty();
        copy.IsFaceDown.Should().BeFalse();
        Size(copy).Should().Be((3, 3));
        game.Services.Effects.Register(AbilityEffects.LoseAll(copy));
        Size(copy).Should().Be((2, 2));
    }

    [Fact]
    public async Task ATransformedCreatureGivesTheFaceThatIsUpWithTheCount()
    {
        using var game = Table(2);
        var delver = Theirs(game, "Delver of Secrets // Insectile Aberration");
        delver.MdfcState!.Transform();

        var copy = await Copy(game, delver);

        game.Services.Effects.Compute(copy).Name.Should().Be("Insectile Aberration");
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();
        Size(copy).Should().Be((3, 3));
        var token = TokenCopy(game, copy);
        Size(token).Should().Be((3, 3));
        game.Services.Effects.Compute(token).Name.Should().Be("Insectile Aberration");
    }

    /// <summary>CR 208.3, 301.7, 707.2: a crewed Vehicle is copied as no creature. It has the count once it is one.</summary>
    [Fact]
    public async Task AVehicleHasTheCountOnceItIsCrewed()
    {
        using var game = Table(2);
        game.Place(game.Alice, "Mountain");
        var copter = Theirs(game, "Smuggler's Copter");
        var pilot = Theirs(game, "Hill Giant");
        game.SetTurn(Last(game));
        await Crew(game, Last(game), copter, pilot);
        copter.IsEffectivelyCreature().Should().BeTrue();

        var copy = await Copy(game, copter);

        copy.Zone.Should().Be(ZoneType.Battlefield);
        copy.IsEffectivelyCreature().Should().BeFalse();
        await Crew(game, game.Alice, copy, (Permanent)game.Place(game.Alice, "Hill Giant"));
        Size(copy).Should().Be((4, 4), "not the printed 3/3");
    }

    /// <summary>CR 704.3, 603.6a, 603.6c: with no land it enters, dies once and both of its triggers are put on the stack.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WithNoLandTheCopyDiesOnceAndItsEntryAndDeathTriggersFire(int seats)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest", "Island", "Swamp"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var died = game.Record<Majik.Core.Events.CardMovedEvent>();
        var solemn = Theirs(game, "Solemn Simulacrum");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        var hand = game.Alice.Zones.Hand.GetCards().Count();

        var copy = await Copy(game, solemn);

        copy.Zone.Should().Be(ZoneType.Graveyard);
        died.Should().ContainSingle(move => ReferenceEquals(move.Card, copy) && move.ToZone == ZoneType.Graveyard);
        game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle().Which.CardTypes.Should().Contain(CardType.Land);
        game.Alice.Zones.Hand.GetCards().Count().Should().Be(hand + 1);
    }

    /// <summary>CR 704.5j, 707.9b: the copies of one legend are not legendary, the copy of a copy by another card included.</summary>
    [Fact]
    public async Task TheLegendItsCopiesAndTheirCopiesAllStay()
    {
        using var game = Table(2);
        var legend = (Permanent)game.Place(game.Alice, "Isamaru, Hound of Konda");
        var first = await Copy(game, legend);
        var second = await Copy(game, first);
        game.Script(game.Alice).QueueFromPile(_ => second);
        var clone = await Cast(game, "Clone", "3U");

        foreach (var hound in new[] { legend, first, second, clone })
        {
            hound.Zone.Should().Be(ZoneType.Battlefield);
            hound.HasEffectiveSupertype(CardSupertype.Legendary).Should().Be(ReferenceEquals(hound, legend));
        }
    }

    /// <summary>CR 109.5, 707.9a: whoever controls the copy, for as long as they do.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATemporaryCopyAndATakenCopyCountForTheirController(int seats)
    {
        using var game = Table(seats);
        var other = Last(game);
        game.Place(other, "Plains");
        var master = await Copy(game, Theirs(game, "Craw Wurm"));
        var mirror = (Permanent)game.Place(other, "Mirage Mirror");
        game.SetTurn(other);
        game.AddMana(other, "2");
        (await game.ActivateAsync(other, mirror.Abilities.OfType<ActivatedAbility>().Single(), master)).Should().BeTrue();
        await game.ResolveAsync();
        Size(mirror).Should().Be((1, 1));

        await ScenarioKit.Cast(game, other, "Act of Treason", "2R", master);
        await game.ResolveAsync();
        Size(master).Should().Be((1, 1));
        game.Services.Effects.ExpireEndOfTurn();
        game.CheckStateBasedActions();
        Size(master).Should().Be((3, 3));
        game.Services.Effects.Compute(mirror).Name.Should().Be("Mirage Mirror");
    }

    /// <summary>CR 707.2: the bots rank what the copy would be. Lost and granted abilities and animation are not copied.</summary>
    [Theory]
    [InlineData("a creature that lost flying", false)]
    [InlineData("a creature that lost flying", true)]
    [InlineData("an animated land", false)]
    [InlineData("an animated land", true)]
    public async Task BothBotsRankWhatTheCopyWouldHave(string what, bool mainBot)
    {
        using var game = Table(2);
        var other = Last(game);
        string expected;
        if (what == "an animated land")
        {
            var land = Theirs(game, "Mutavault");
            Theirs(game, "Grizzly Bears");
            game.SetTurn(other);
            game.AddMana(other, "1");
            (await game.ActivateAsync(other, land.Abilities.OfType<ActivatedAbility>()
                .Single(a => a.Label?.Contains("becomes", StringComparison.Ordinal) == true))).Should().BeTrue();
            await game.ResolveAsync();
            land.IsEffectivelyCreature().Should().BeTrue();
            expected = "Grizzly Bears";
        }
        else
        {
            var wurm = Theirs(game, "Craw Wurm");
            var crow = Theirs(game, "Storm Crow");
            game.Services.Effects.Register(AbilityEffects.LoseAll(crow));
            game.SetTurn(other);
            await ScenarioKit.Cast(game, other, "Flight", "U", wurm);
            await game.ResolveAsync();
            wurm.HasEffectiveKeyword("Flying").Should().BeTrue();
            expected = "Storm Crow";
        }

        game.SetTurn(game.Alice);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, CloneMaster, "5U");
        game.SetAgent(game.Alice, mainBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false)) : new HeuristicBotAgent());
        await game.ResolveAsync();

        game.Services.Effects.Compute(copy).Name.Should().Be(expected);
        Size(copy).Should().Be((3, 3));
    }

    private static async Task Crew(TestGame game, Player player, Permanent vehicle, Permanent pilot)
    {
        game.Script(player).QueueFromBattlefield(pilot);
        game.Script(player).QueueChoice(_ => [pilot]);
        (await game.ActivateAsync(player, vehicle.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true))).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static Permanent TokenCopy(TestGame game, Permanent source) =>
        Majik.Core.Tokens.TokenFactory.CreateCopies(source, game.Alice, zones: game.Services.Zones).Single();

    private static TestGame Table(int seats, string[]? deck = null)
    {
        var game = new TestGame(new TestSeat(Deck: deck), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        foreach (var land in new[] { "Forest", "Island", "Swamp" }) game.Place(game.Alice, land);
        return game;
    }

    private static Player Last(TestGame game) => game.Game.PlayersAsSetUp[^1];

    private static Permanent Theirs(TestGame game, string name) => (Permanent)game.Place(Last(game), name);

    private static (int, int) Size(Permanent card) => (card.GetEffectivePower(), card.GetEffectiveToughness());

    private static async Task<Permanent> Copy(TestGame game, Permanent source)
    {
        game.Script(game.Alice).QueueFromPile(offered => offered.Single(card => ReferenceEquals(card, source)));
        return await Cast(game, CloneMaster, "5U");
    }

    private static async Task<Permanent> Cast(TestGame game, string name, string mana)
    {
        game.SetTurn(game.Alice);
        var card = (Permanent)await ScenarioKit.Cast(game, game.Alice, name, mana);
        await game.ResolveAsync();
        return card;
    }
}
