using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"When this Aura enters, tap enchanted creature and you become the monarch." (CR 603.6a, 701.26a, 726.3), with the
/// static untap rule of the same card (CR 502.3).</summary>
[OwnCardRows("the entry without a cast, a leaving Aura or monarch, and each restricted enchant offer")]
public sealed class TapHostAndCrownInAGameTests
{
    private const string Card = "Fall from Favor";

    private static TestGame Table(int seats)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Forest", 14)]);
        var game = new TestGame(alice: Seat(), bob: Seat(), carol: seats >= 3 ? Seat() : null, dave: seats >= 4 ? Seat() : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static async Task<(Permanent Aura, Permanent Host)> Cast(TestGame game, bool tappedHost = false)
    {
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        if (tappedHost) host.Tap();
        var aura = (Permanent)game.Place(game.Alice, Card, ZoneType.Hand);
        game.AddMana(game.Alice, "2U");
        Assert.True(await game.CastAsync(game.Alice, aura, host));
        await game.ResolveAsync();
        return (aura, host);
    }

    /// <summary>An Aura that taps what it enters on and lets it untap again: its enchant line is played here.</summary>
    internal static bool OnlyTapsItsHost(CardEntity card) =>
        card.OracleText is { } text && text.StartsWith("Enchant creature", StringComparison.Ordinal)
        && text.Contains("When this Aura enters, tap enchanted creature.", StringComparison.Ordinal)
        && !text.Contains("untap", StringComparison.OrdinalIgnoreCase);

    // CR 303.4, 702.5: the Aura is offered every creature and no other permanent, attaches, and taps what it enters on.
    [Theory]
    [InlineData("Colossification", 2)]
    [InlineData("Colossification", 4)]
    public async Task TheAuraEnchantsAnyCreatureAndTapsIt(string name, int seats)
    {
        using var game = Table(seats);
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.Place(game.Bob, "Sol Ring");
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        KeywordLines.Give(game, game.Alice, KeywordLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
        var offered = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, own));
        Assert.Equal(2, offered.Count);
        Assert.Contains(own, offered);
        Assert.Contains(theirs, offered);
        await game.ResolveAsync();
        Assert.Same(own, aura.AttachedTo);
        Assert.True(own.IsTapped);
        // CR 502.3: nothing holds it, so it untaps in its controller's untap step.
        await game.RunTurnAsync(game.Alice);
        Assert.False(own.IsTapped);
    }

    private static int Library(Player player) => player.Zones.Library.GetCards().Count();

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCreatureIsHeldUntilItsControllerTakesTheCrownInCombat(int seats)
    {
        using var game = Table(seats);
        var attacker = (Creature)game.Place(game.Bob, "Hill Giant");
        var (aura, host) = await Cast(game);
        Assert.Same(host, aura.AttachedTo);
        Assert.True(host.IsTapped);
        Assert.Same(game.Alice, game.Game.Monarch);

        // CR 726.2. The monarch draws at her own end step, besides her draw for the turn.
        var library = Library(game.Alice);
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(library - 2, Library(game.Alice));

        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        var bobs = Library(game.Bob);
        await game.RunTurnAsync(game.Bob, 3);
        // Still tapped in his untap step; he takes the crown with the hit and draws at his end step.
        Assert.True(host.IsTapped);
        Assert.Same(game.Bob, game.Game.Monarch);
        Assert.Equal(bobs - 2, Library(game.Bob));

        await game.RunTurnAsync(game.Bob, 3 + seats);
        Assert.False(host.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureAlreadyTappedStillGivesTheCrown(int seats)
    {
        using var game = Table(seats);
        var (_, host) = await Cast(game, tappedHost: true);
        Assert.True(host.IsTapped);
        Assert.Same(game.Alice, game.Game.Monarch);
    }

    // CR 303.4f, 603.6a: an Aura put onto the battlefield without being cast has its host and its ability.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAuraThatEntersWithoutBeingCastTapsAndCrownsItsController(int seats)
    {
        using var game = Table(seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, Card, ZoneType.Hand);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice, auraEntry: AuraEntry.AttachedTo(host));
        await game.ResolveAsync();
        Assert.True(host.IsTapped);
        Assert.Same(game.Alice, game.Game.Monarch);
    }

    // CR 113.7a, 608.2h: the Aura gone before the ability resolves, the creature it enchanted last is tapped.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheAuraLeavingFirstStillTapsItsLastHost(int seats)
    {
        using var game = Table(seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, Card, ZoneType.Hand);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice, auraEntry: AuraEntry.AttachedTo(host));
        game.Leave(aura, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.True(host.IsTapped);
        Assert.Same(game.Alice, game.Game.Monarch);
    }

    // CR 303.4m, 608.2c, 603.3a: the creature the Aura is on as the ability resolves is tapped, whoever controls it by then,
    // and the crown goes to the player who controlled the Aura as it entered.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheHostAndTheControllersMayChangeBeforeItResolves(int seats)
    {
        using var game = Table(seats);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var next = (Permanent)game.Place(game.Bob, "Hill Giant");
        var aura = (Permanent)game.Place(game.Alice, Card, ZoneType.Hand);
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice, auraEntry: AuraEntry.AttachedTo(first));
            aura.AttachTo(next);
            next.ChangeController(game.Alice);
            aura.ChangeController(game.Players[^1]);
        }

        await game.ResolveAsync();
        Assert.False(first.IsTapped);
        Assert.True(next.IsTapped);
        Assert.Same(game.Alice, game.Game.Monarch);
        // CR 502.3: the rule asks the creature's controller, who holds the crown.
        await game.RunTurnAsync(game.Alice);
        Assert.False(next.IsTapped);
    }

    // CR 608.2b, 608.3b: power 3 is allowed and power 4 is not, as the target is chosen and again as the Aura resolves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RunnersBaneTakesPowerThreeAndNoMore(int seats)
    {
        using var game = Table(seats);
        var three = (Permanent)game.Place(game.Bob, "Hill Giant");
        var four = (Permanent)game.Place(game.Bob, "Hill Giant");
        four.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var aura = (Permanent)game.Place(game.Alice, "Runner's Bane", ZoneType.Hand);
        game.AddMana(game.Alice, "1U");
        Assert.Equal([three], await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, three)));
        three.Counters.Add(CounterType.PlusOnePlusOne, 1);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.False(three.IsTapped);
    }

    // CR 400.7: a creature that left and came back is a new object, which the ability does not tap.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReturnedCreatureIsNotTapped(int seats)
    {
        using var game = Table(seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, Card, ZoneType.Hand);
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice, auraEntry: AuraEntry.AttachedTo(host));
            game.Services.Zones.MoveCard(host, ZoneType.Battlefield, ZoneType.Hand);
            game.Services.Zones.MoveCard(host, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
        }

        await game.ResolveAsync();
        Assert.False(host.IsTapped);
        Assert.Same(game.Alice, game.Game.Monarch);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    // CR 707.2: a copy of the Aura has the same ability, for its own controller.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheAuraCrownsItsOwnController(int seats)
    {
        using var game = Table(seats);
        var (aura, _) = await Cast(game);
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope())
            Assert.Single(TokenFactory.CreateCopies(aura, game.Bob, 1, game.Services.Zones, auraEntry: AuraEntry.AttachedTo(other)));
        await game.ResolveAsync();
        Assert.True(other.IsTapped);
        Assert.Same(game.Bob, game.Game.Monarch);
    }

    // CR 726.4: a monarch who leaves hands the crown to the active player, here the creature's controller, who may then
    // untap it (CR 502.3).
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AMonarchLeavingCrownsTheActivePlayerWhoThenUntaps(int seats)
    {
        using var game = Table(seats);
        var (_, host) = await Cast(game);
        using (game.Game.EnterScope()) Assert.True(game.Game.BecomeMonarch(game.Carol));
        game.SetTurn(game.Bob);
        using (game.Game.EnterScope()) game.Game.Leave(game.Carol, LeaveReason.Conceded);
        Assert.Same(game.Bob, game.Game.Monarch);
        Assert.True(host.IsTapped);
        await game.RunTurnAsync(game.Bob, 2);
        Assert.False(host.IsTapped);
    }

    // CR 303.4a, 704.5m: Roots and Runner's Bane are offered only what their enchant words allow, and fall off a creature
    // that stops being it.
    [Theory]
    [InlineData("Roots", 2)]
    [InlineData("Roots", 4)]
    [InlineData("Runner's Bane", 2)]
    [InlineData("Runner's Bane", 4)]
    public async Task ARestrictedAuraIsOfferedOnlyItsSetAndFallsOff(string name, int seats)
    {
        using var game = Table(seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        // A 2/2 flier for Runner's Bane to take, and a 6/4 without flying for Roots to take.
        var drake = (Permanent)game.Place(game.Bob, "Wind Drake");
        var wurm = (Permanent)game.Place(game.Bob, "Craw Wurm");
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        KeywordLines.Give(game, game.Alice, KeywordLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
        var offered = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, host));
        Permanent[] legal = name == "Roots" ? [host, wurm] : [host, drake];
        Assert.Equal(legal.Length, offered.Count);
        Assert.All(legal, creature => Assert.Contains(creature, offered));
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
        Assert.True(host.IsTapped);

        using (game.Game.EnterScope())
        {
            if (name == "Roots") EffectDef.GrantKeywords.GrantTo(host, "Flying");
            else host.Counters.Add(CounterType.PlusOnePlusOne, 2);
        }

        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    // CR 603.4: So Shiny asks for a token as its Aura enters and again as the ability resolves.
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task SoShinyTapsAndScriesOnlyWithAToken(int seats, bool token, bool leaves)
    {
        using var game = Table(seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        mine.IsToken = token;
        var aura = (Permanent)game.Place(game.Alice, "So Shiny", ZoneType.Hand);
        var scries = 0;
        game.Services.EventBus.Subscribe<KeywordActionEvent>(e =>
        {
            if (e.Action.Equals("scry", StringComparison.OrdinalIgnoreCase) && e.Player == game.Alice) scries += e.Amount;
        });
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice, auraEntry: AuraEntry.AttachedTo(host));
        if (leaves) game.Leave(mine, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(token && !leaves, host.IsTapped);
        Assert.Equal(token && !leaves ? 2 : 0, scries);
    }

    // CR 303.4, 502.3: "Enchant artifact or creature" holds an artifact as well.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MalfunctionTapsAndHoldsAnArtifact(int seats)
    {
        using var game = Table(seats);
        var ring = (Permanent)game.Place(game.Bob, "Sol Ring");
        var aura = (Permanent)game.Place(game.Alice, "Malfunction", ZoneType.Hand);
        KeywordLines.Give(game, game.Alice, KeywordLines.Mana(EmbeddedCardRepository.Shared.GetByName("Malfunction")!.ManaCost));
        Assert.True(await game.CastAsync(game.Alice, aura, ring));
        await game.ResolveAsync();
        Assert.Same(ring, aura.AttachedTo);
        Assert.True(ring.IsTapped);
        await game.RunTurnAsync(game.Bob);
        Assert.True(ring.IsTapped);
    }

    // A bot's look-ahead untaps the same permanents (CR 502.3).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForkHoldsTheCreatureAndKeepsTheCrown(int seats)
    {
        using var game = Table(seats);
        var (_, host) = await Cast(game);
        var fork = SandboxGame.From(game.Players, new GameRandom(5), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var copy = (Permanent)fork.State.CardMap[host.InstanceId];
        using (fork.Driver.Open()) await fork.Driver.RunTurnAsync(copy.Controller!, 2);
        Assert.True(copy.IsTapped);
        Assert.Same(fork.State.PlayerMap[game.Alice], copy.Controller!.Game!.Monarch);
    }

    // The saved game replays the cast, the trigger and the untap step, and a holder who leaves hands the crown on (CR 726.4).
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheSavedGameReplaysTheCastAndTheCrown(int seats, bool concede)
    {
        GameFacade Position()
        {
            var caster = new Seat(Hand: [Card], Battlefield: ["Island", "Island", "Island"]);
            var holder = new Seat(Battlefield: ["Grizzly Bears"]);
            var table = seats == 2 ? LiveTable.Create(caster, holder) : LiveTable.Create(caster, holder, new Seat(), new Seat());
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(726));
        using var game = Position();
        var host = game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 4, rng: new GameRandom(726));
        var cast = false;
        Task? departure = null;
        while (true)
        {
            var next = prompts.Reader.ReadAsync().AsTask();
            Assert.Same(next, await Task.WhenAny(next, game.FullGameTask!).WaitAsync(HangGuard.Bound));
            var prompt = await next;
            var priority = prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));
            // Stop in the third turn, after the holder's untap step.
            if (priority && game.ActivePlayerId == game.Bob.Id) break;
            if (!cast && priority && prompt.PlayerId == game.Alice.Id && game.ActivePlayerId == game.Alice.Id
                && prompt.LegalActions?.CastableCardIds.Count > 0)
            {
                cast = true;
                await game.SubmitAsync(LiveTable.Cast(game.Alice.Zones.Hand.GetCards().Single(c => c.Name == Card))
                    with { PlayerId = game.Alice.Id }).WaitAsync(HangGuard.Bound);
                continue;
            }

            if (concede && priority && departure is null && cast && game.GetState().Stack.Count == 0)
            {
                departure = game.ConcedeAsync(game.Seats[3].Id);
                continue;
            }

            var command = prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                ? new ChooseTargetsCommand([host.InstanceId])
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(game, prompt);
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        if (concede) await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);
        Assert.True(cast);
        var saved = game.SaveSnapshot();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(726));
        using var replay = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);
        foreach (var facade in new[] { game, replay })
        {
            Assert.Equal(facade.Alice.Id, facade.GetState().MonarchPlayerId);
            Assert.True(facade.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single().IsTapped);
        }
    }
}
