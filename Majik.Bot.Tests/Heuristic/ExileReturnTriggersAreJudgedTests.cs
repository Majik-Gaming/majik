using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>
/// The bot's targets and "may" answers for a trigger that exiles something and returns it: a token never comes back
/// (CR 111.7), a permanent goes back to its owner (CR 110.2a), and two such entry abilities do not answer each other
/// for ever (CR 734.2).
/// </summary>
public sealed class ExileReturnTriggersAreJudgedTests
{
    private static TestGame Table(int seats = 2)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
        var game = seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1)));
        game.SetTurn(game.Alice);
        return game;
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    // A 1/1 creature token of the player's.
    private static async Task<Permanent> Token(TestGame game, Player player)
    {
        var before = player.Zones.Battlefield.GetCards().ToHashSet();
        game.AddMana(player, "1W");
        (await game.CastAsync(player, game.Place(player, "Raise the Alarm", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();
        var made = player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => !before.Contains(card)).ToArray();
        game.Leave(made[1], ZoneType.Graveyard);
        return made[0];
    }

    private static async Task EndStep(TestGame game)
    {
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
    }

    [Theory]
    [InlineData("Teleportation Circle", false)] // up to one
    [InlineData("Conjurer's Closet", false)]    // a target, and "may"
    [InlineData("Teleportation Circle", true)]
    [InlineData("Conjurer's Closet", true)]
    public async Task ItKeepsItsOnlyToken(string name, bool engineBot)
    {
        using var game = Table();
        if (engineBot) game.SetAgent(game.Alice, new HeuristicBotAgent());
        var token = await Token(game, game.Alice);
        Put(game, game.Alice, name);

        await EndStep(game);

        token.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 603.6a: entry damage is used again only on an opponent's side, and never for the bot's last life (CR 704.5a).
    [Theory]
    [InlineData("Flametongue Kavu", true, 20, true)]
    [InlineData("Flametongue Kavu", false, 20, false)]
    [InlineData("Lava Hounds", true, 4, false)]
    public async Task ItUsesEntryDamageAgainOnlyWhereItHurtsAnOpponent(string name, bool theyHaveACreature, int life, bool again)
    {
        using var game = Table();
        var own = Put(game, game.Alice, name);
        var theirs = theyHaveACreature ? Put(game, game.Bob, "Hill Giant") : null;
        Put(game, game.Alice, "Teleportation Circle");
        game.Alice.LifeTotal = life;
        var before = own.Ref;

        await EndStep(game);

        own.Zone.Should().Be(ZoneType.Battlefield);
        own.Ref.Equals(before).Should().Be(!again);
        game.Alice.LifeTotal.Should().Be(life);
        if (theirs is not null) theirs.Zone.Should().Be(again ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 400.7: the counters would not come back. With nothing to save it from, the bot says no.
    [Theory]
    [InlineData("Teleportation Circle")]
    [InlineData("Conjurer's Closet")]
    public async Task ItKeepsACreatureWithCounters(string name)
    {
        using var game = Table();
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        using (game.Game.EnterScope()) CountersService.Add(visionary, CounterType.PlusOnePlusOne, 2);
        Put(game, game.Alice, name);

        await EndStep(game);

        visionary.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    [Theory]
    [InlineData("Flickerwisp")]
    [InlineData("Glimmerpoint Stag")]
    public async Task ItExilesAnOpponentsTokenForGood(string name)
    {
        using var game = Table(4);
        var mine = await Token(game, game.Alice);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        var theirs = await Token(game, game.Carol);
        Put(game, game.Bob, "Hill Giant");
        var was = bear.Ref;

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        theirs.Zone.Should().NotBe(ZoneType.Battlefield);
        mine.Zone.Should().Be(ZoneType.Battlefield);
        bear.Ref.Should().Be(was);
    }

    [Theory]
    [InlineData("Flickerwisp")]
    [InlineData("Glimmerpoint Stag")]
    public async Task ItUsesItsOwnEntryAgain_NotAnOpponents(string name)
    {
        using var game = Table(4);
        var mine = Put(game, game.Alice, "Elvish Visionary");
        var token = await Token(game, game.Alice);
        var theirs = Put(game, game.Bob, "Elvish Visionary");

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        mine.Zone.Should().Be(ZoneType.Exile);
        (token.Zone, theirs.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Battlefield));
        await EndStep(game);
        mine.Zone.Should().Be(ZoneType.Battlefield);
    }

    // A required target: an opponent's creature gone until the end step costs the bot less than its token for good.
    [Theory]
    [InlineData("Flickerwisp")]
    [InlineData("Glimmerpoint Stag")]
    public async Task ARequiredTargetIsNotItsToken(string name)
    {
        using var game = Table();
        var token = await Token(game, game.Alice);
        var theirs = Put(game, game.Bob, "Hill Giant");

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        (token.Zone, theirs.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Exile));
    }

    // CR 110.2a: returned "under its owner's control", a stolen creature is given back.
    [Fact]
    public async Task ItDoesNotGiveAStolenCreatureBack()
    {
        using var game = Table();
        var stolen = (Permanent)game.Place(game.Bob, "Elvish Visionary", ZoneType.Graveyard);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(stolen, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();
        stolen.Controller.Should().BeSameAs(game.Alice);
        Put(game, game.Alice, "Teleportation Circle");

        await EndStep(game);

        stolen.Controller.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public async Task DisplacerKitten_TakesTheOneThatGains_AndNoneWhenNoneDoes()
    {
        using var game = Table();
        var kitten = Put(game, game.Alice, "Displacer Kitten");
        var token = await Token(game, game.Alice);
        var theirs = Put(game, game.Bob, "Elvish Visionary");
        var was = (kitten.Ref, theirs.Ref);

        game.AddMana(game.Alice, "2");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Mind Stone", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();
        token.Zone.Should().Be(ZoneType.Battlefield);
        (kitten.Ref, theirs.Ref).Should().Be(was);

        var visionary = Put(game, game.Alice, "Elvish Visionary");
        var before = visionary.Ref;
        game.AddMana(game.Alice, "2");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Mind Stone", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();
        visionary.Ref.Should().NotBe(before);
        token.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 734.2: a player may choose to go on with such a loop for ever; the bot does not start it.
    [Theory]
    [InlineData("Felidar Guardian", "Restoration Angel")]
    [InlineData("Restoration Angel", "Felidar Guardian")]
    [InlineData("Felidar Guardian", "Felidar Guardian")]
    [InlineData("Wispweaver Angel", "Wispweaver Angel")]
    [InlineData("Felidar Guardian", "Icewind Stalwart")]
    [InlineData("Icewind Stalwart", "Felidar Guardian")]
    public async Task TwoEntryAbilitiesDoNotAnswerEachOtherForEver(string first, string second)
    {
        using var game = Table();
        Put(game, game.Alice, first);
        var entries = game.Record<CardMovedEvent>();

        await game.EnterAsync(game.Alice, second);
        await game.ResolveAsync();

        entries.Count(moved => moved.ToZone == ZoneType.Battlefield).Should().BeLessThan(4);
        game.Alice.HasLost.Should().BeFalse();
    }

    // CR 603.3d: with an opposing creature Man-o'-War's entry is worth using again; without one it could only take the bot's own.
    [Theory]
    [InlineData("Conjurer's Closet", true)]
    [InlineData("Conjurer's Closet", false)]
    [InlineData("Teleportation Circle", true)]
    [InlineData("Teleportation Circle", false)]
    public async Task AReturnToHandEntryIsUsedAgainOnlyOnAnOpponents(string name, bool opposing)
    {
        using var game = Table();
        var war = Put(game, game.Alice, "Man-o'-War");
        var bear = Put(game, game.Alice, "Hill Giant");
        var theirs = opposing ? Put(game, game.Bob, "Hill Giant") : null;
        var was = war.Ref;
        Put(game, game.Alice, name);

        await EndStep(game);

        (war.Ref != was).Should().Be(opposing);
        (war.Zone, bear.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Battlefield));
        theirs?.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 734.2: a return to hand and an exile and return, each an entry ability, do not keep a turn going, in either bot.
    [Theory]
    [CombinatorialTurns]
    public async Task ATurnWithBothKindsOfEntryEnds(bool engineBot, bool opposing, string inPlay, string[] hand)
    {
        using var game = Table();
        if (engineBot) game.SetAgent(game.Alice, new HeuristicBotAgent());
        Put(game, game.Alice, inPlay);
        foreach (var land in Enumerable.Repeat("Plains", 6).Concat(Enumerable.Repeat("Island", 6))) Put(game, game.Alice, land);
        foreach (var name in hand) game.Place(game.Alice, name, ZoneType.Hand);
        if (opposing) Put(game, game.Bob, "Hill Giant");
        var entries = game.Record<CardMovedEvent>();
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Alice);

        casts.Count.Should().BeInRange(1, 8);
        entries.Count(moved => moved.ToZone == ZoneType.Battlefield).Should().BeLessThan(20);
        game.Players.Should().OnlyContain(player => !player.HasLost);
    }

    private sealed class CombinatorialTurnsAttribute : Xunit.Sdk.DataAttribute
    {
        public override IEnumerable<object[]> GetData(System.Reflection.MethodInfo testMethod) =>
            from engineBot in new[] { false, true }
            from opposing in new[] { false, true }
            from cards in new[]
            {
                ("Man-o'-War", new[] { "Felidar Guardian", "Restoration Angel" }),
                ("Felidar Guardian", new[] { "Man-o'-War", "Icewind Stalwart" }),
                ("Kor Skyfisher", new[] { "Felidar Guardian", "Man-o'-War" }),
                ("Wispweaver Angel", new[] { "Aether Adept", "Flickerwisp" }),
                ("Displacer Kitten", new[] { "Mind Stone", "Man-o'-War", "Felidar Guardian" }),
            }
            select new object[] { engineBot, opposing, cards.Item1, cards.Item2 };
    }
}
