using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// When an activated counter placement picks its recipients: the source only while it is the same object (CR 400.7,
/// 113.7a), the enchanted creature as the ability resolves or the one the Aura was last on (CR 608.2h), a group as it
/// resolves (CR 608.2c), and each target checked then (CR 608.2b).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class PutCountersActivationTimingTests
{
    private const string Self = "Carnivorous Moss-Beast";
    private const string Aura = "Daily Regimen";
    private const string Group = "Agent Phil Coulson";
    private const string Target = "Goblin-town";

    [Fact]
    public async Task ASourceBlinkedInResponse_GetsNoCounter()
    {
        using var game = NewGame();
        var beast = Put(game, game.Alice, Self);
        game.AddMana(game.Alice, "GGGGGGG");
        (await game.ActivateAsync(game.Alice, Only(beast))).Should().BeTrue();

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(beast, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(beast, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }
        await game.ResolveAsync();

        Counters(beast).Should().Be(0);
    }

    // CR 113.7a: the ability is independent of its sacrificed source.
    [Theory]
    [InlineData("Myr Scrapling")]
    [InlineData("Novice Dissector")]
    public async Task ASourceThatIsGone_StillPutsItsCounterOnTheTarget(string name)
    {
        using var game = NewGame(3);
        var source = Put(game, game.Alice, name);
        var victim = Put(game, game.Carol, "Grizzly Bears");
        var fodder = Put(game, game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "B");
        game.Script(game.Alice).QueueChoice(legal => [legal.Single(candidate => ReferenceEquals(candidate, fodder))]);
        (await game.ActivateAsync(game.Alice, Only(source), victim)).Should().BeTrue();
        if (source.Zone == ZoneType.Battlefield)
            using (game.Game.EnterScope())
                game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();

        Counters(victim).Should().Be(1);
    }

    // CR 701.21a, 400.7: "a creature" may be the source, which then is not there to take its counter.
    [Fact]
    public async Task ASourceSacrificedToItsOwnCost_GivesNobodyACounter()
    {
        using var game = NewGame();
        var thrinax = Put(game, game.Alice, "Scarland Thrinax");
        var bear = Put(game, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueChoice(legal => [legal.Single(candidate => ReferenceEquals(candidate, thrinax))]);
        (await game.ActivateAsync(game.Alice, Only(thrinax))).Should().BeTrue();
        await game.ResolveAsync();

        thrinax.Zone.Should().Be(ZoneType.Graveyard);
        new[] { thrinax, bear }.Select(Counters).Should().Equal(0, 0);
    }

    // CR 302.6: a creature's {T} waits for a turn under its controller; tapping others for a cost without {T} does not.
    [Fact]
    [ExpectsContainedFault]
    public async Task ASummoningSickCreature_CannotPayTheTapSymbol_ButCanPayATapCostWithoutIt()
    {
        using var game = NewGame();
        var phil = Put(game, game.Alice, Group);
        var gemguard = Put(game, game.Alice, "Adaptive Gemguard");
        phil.HasSummoningSickness = gemguard.HasSummoningSickness = true;

        (await game.ActivateAsync(game.Alice, Only(phil))).Should().BeFalse();
        (await game.ActivateAsync(game.Alice, Only(gemguard))).Should().BeTrue();
        await game.ResolveAsync();

        Counters(gemguard).Should().Be(1);
        new[] { phil, gemguard }.Should().OnlyContain(permanent => permanent.IsTapped);
    }

    // CR 603.10a: the creature the cost sacrifices had its counter as it died, so the Shadowcat draws.
    [Fact]
    public async Task ShadowcatsOwnCost_TriggersItsDraw()
    {
        using var game = NewGame();
        var cat = Put(game, game.Alice, "Skyclave Shadowcat");
        var bear = Put(game, game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope()) bear.Counters.Add(CounterType.PlusOnePlusOne, 1);
        game.AddMana(game.Alice, "BB");
        var hand = game.Alice.Zones.Hand.Count;
        (await game.ActivateAsync(game.Alice, Only(cat))).Should().BeTrue();
        await game.ResolveAsync();

        Counters(cat).Should().Be(1);
        game.Alice.Zones.Hand.Count.Should().Be(hand + 1);
    }

    // CR 115.1c: "another" does not offer the source.
    [Fact]
    [ExpectsContainedFault]
    public async Task AnotherTargetCreature_DoesNotOfferTheSource()
    {
        using var game = NewGame();
        var herald = Put(game, game.Alice, "Herald of the Sun");
        game.AddMana(game.Alice, "WWWW");

        (await game.ActivateAsync(game.Alice, Only(herald), herald)).Should().BeFalse();
        Counters(herald).Should().Be(0);
    }

    // CR 608.2b: "you control" is checked again as the ability resolves.
    [Fact]
    public async Task ATargetThatChangesController_GetsNoCounters()
    {
        using var game = NewGame(3);
        var land = Put(game, game.Alice, Target);
        var goblin = Put(game, game.Alice, "Raging Goblin");
        game.AddMana(game.Alice, "BBBRRR");
        (await game.ActivateAsync(game.Alice, Only(land), goblin)).Should().BeTrue();
        using (game.Game.EnterScope())
            game.Services.Effects.Register(ControlEffects.Gain(goblin, game.Carol));
        await game.ResolveAsync();

        Counters(goblin).Should().Be(0);
    }

    // CR 602.5d: a sorcery-speed activation is refused outside the main phase.
    [Fact]
    [ExpectsContainedFault]
    public async Task ActivateOnlyAsASorcery_IsRefusedInTheUpkeep()
    {
        using var game = NewGame();
        var tenderfoot = Put(game, game.Alice, "Intrepid Tenderfoot");
        game.SetTurn(game.Alice, StepStateType.Upkeep);
        game.AddMana(game.Alice, "GGG");

        (await game.ActivateAsync(game.Alice, Only(tenderfoot))).Should().BeFalse();
        game.SetTurn(game.Alice);
        (await game.ActivateAsync(game.Alice, Only(tenderfoot))).Should().BeTrue();
        await game.ResolveAsync();
        Counters(tenderfoot).Should().Be(1);
    }

    // CR 608.2c, 109.5: the group is the controller's creatures as the ability resolves.
    [Fact]
    public async Task AGroup_IsPickedAsTheAbilityResolves()
    {
        using var game = NewGame(4);
        var phil = Put(game, game.Alice, Group);
        phil.ClearSummoningSickness();
        var stolen = Put(game, game.Alice, "Woodland Changeling");
        var taken = Put(game, game.Carol, "Woodland Changeling");
        (await game.ActivateAsync(game.Alice, Only(phil))).Should().BeTrue();

        var late = Put(game, game.Alice, "Woodland Changeling");
        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Carol));
            game.Services.Effects.Register(ControlEffects.Gain(taken, game.Alice));
        }
        await game.ResolveAsync();
        var after = Put(game, game.Alice, "Woodland Changeling");

        new[] { phil, late, after, stolen, taken }.Select(Counters).Should().Equal(0, 1, 0, 0, 1);
    }

    // CR 303.4a, 702.5a: cast from hand, the Aura takes a creature as its target and enters attached to it.
    [Fact]
    public async Task DailyRegimen_IsCastOntoACreature_AndNothingElse()
    {
        using var game = new TestGame(alice: new(Deck: [Aura]), playersGame: true);
        var aura = (Permanent)Assert.Single(game.Alice.Zones.Library.GetCards());
        game.Services.Zones.MoveCard(aura, ZoneType.Library, ZoneType.Hand);
        var bear = Put(game, game.Bob, "Grizzly Bears");
        var land = Put(game, game.Alice, "Plains");
        game.AddMana(game.Alice, "W");

        (await game.CastAsync(game.Alice, aura, bear)).Should().BeTrue();
        await game.ResolveAsync();

        aura.AttachedTo.Should().BeSameAs(bear);
        land.Attachments.Should().BeEmpty();
    }

    /// <summary>The Auras whose "Enchant creature" line is played here, by
    /// <see cref="DailyRegimen_IsCastOntoACreature_AndNothingElse"/>.</summary>
    internal static bool SelectsEnchant(CardEntity card) => card.Name == Aura;

    public enum Departure
    {
        Moved,
        AuraGone,
        AuraAndHostGone,
        AuraGoneAndHostBlinked,
        AuraBlinked,
    }

    // CR 608.2h, 400.7: the creature enchanted as the ability resolves; with the Aura gone, the one it was last on.
    [Theory]
    [InlineData(Departure.Moved, 0, 1)]
    [InlineData(Departure.AuraGone, 1, 0)]
    [InlineData(Departure.AuraAndHostGone, 0, 0)]
    [InlineData(Departure.AuraGoneAndHostBlinked, 0, 0)]
    [InlineData(Departure.AuraBlinked, 1, 0)]
    public async Task TheEnchantedCreature_IsFoundAsTheAbilityResolves(Departure departure, int firstGets, int secondGets)
    {
        using var game = NewGame(3);
        var aura = Put(game, game.Alice, Aura);
        var first = Put(game, game.Carol, "Grizzly Bears");
        var second = Put(game, game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope()) aura.AttachTo(first);
        game.AddMana(game.Alice, "WW");
        (await game.ActivateAsync(game.Alice, Only(aura))).Should().BeTrue();

        using (game.Game.EnterScope())
        {
            var zones = game.Services.Zones;
            if (departure == Departure.Moved) aura.AttachTo(second);
            else zones.MoveCard(aura, ZoneType.Battlefield, ZoneType.Graveyard);
            if (departure == Departure.AuraAndHostGone) zones.MoveCard(first, ZoneType.Battlefield, ZoneType.Graveyard);
            if (departure == Departure.AuraGoneAndHostBlinked)
            {
                zones.MoveCard(first, ZoneType.Battlefield, ZoneType.Exile);
                zones.MoveCard(first, ZoneType.Exile, ZoneType.Battlefield, game.Carol);
            }

            if (departure == Departure.AuraBlinked)
            {
                zones.MoveCard(aura, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
                aura.AttachTo(second);
            }
        }
        await game.ResolveAsync();

        Counters(first).Should().Be(firstGets);
        Counters(second).Should().Be(secondGets);
    }

    // CR 603.2c: a "one or more counters are put on" trigger fires once for each creature of one placement.
    [Fact]
    public async Task APutOnTrigger_TriggersOnceForEachCreature()
    {
        using var game = NewGame();
        var phil = Put(game, game.Alice, Group);
        phil.ClearSummoningSickness();
        Put(game, game.Alice, "Woodland Changeling");
        Put(game, game.Alice, "Woodland Changeling");
        Put(game, game.Alice, "Animation Module");
        (await game.ActivateAsync(game.Alice, Only(phil))).Should().BeTrue();
        game.AddMana(game.Alice, "GG");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(permanent => permanent.IsToken).Should().Be(2);
    }

    // CR 707.10, 707.10c: a copy of the ability takes a new target.
    [Fact(Skip = "Blocked by https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=351187082")]
    public async Task ACopiedAbility_PutsItsCounterOnItsOwnTarget()
    {
        using var game = NewGame();
        var veteran = Put(game, game.Alice, "Tempered Veteran");
        var first = Put(game, game.Alice, "Grizzly Bears");
        var second = Put(game, game.Alice, "Grizzly Bears");
        var engine = Put(game, game.Alice, "Lithoform Engine");
        veteran.ClearSummoningSickness();
        engine.ClearSummoningSickness();
        game.AddMana(game.Alice, "WWWWWWCCCCCC");
        (await game.ActivateAsync(game.Alice, Targeting(veteran), first)).Should().BeTrue();
        var original = game.Services.Stack.Top!;
        (await game.ActivateAsync(game.Alice, CopyAbility(engine), original)).Should().BeTrue();
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([second]);
        await game.ResolveAsync();

        new[] { first, second }.Select(Counters).Should().Equal(1, 1);
    }

    // A fork taken with the ability on the stack resolves it for itself and leaves the game alone.
    [Fact(Skip = "Blocked by https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348858218")]
    public async Task AForkWithTheAbilityOnTheStack_GivesTheSameCounters()
    {
        using var game = NewGame(3);
        var aura = Put(game, game.Alice, Aura);
        var bear = Put(game, game.Carol, "Grizzly Bears");
        using (game.Game.EnterScope()) aura.AttachTo(bear);
        game.Place(game.Carol, "Hardened Scales");
        game.AddMana(game.Alice, "WW");
        (await game.ActivateAsync(game.Alice, Only(aura))).Should().BeTrue();

        var agent = new ScriptedAgent { PlainAnswers = true };
        var fork = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => agent, game.Services.Stack,
            game.Services.TurnState, EmbeddedCardRepository.Shared);
        var nested = SandboxGame.From(fork.Game.Players, new GameRandom(1), _ => agent, fork.Game.Services.Stack,
            fork.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();
        Counters((Permanent)nested.Game.TryGet(bear.Ref)!).Should().Be(2);
        Counters((Permanent)fork.Game.TryGet(bear.Ref)!).Should().Be(0, "the fork it was taken from is unchanged");
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        Counters((Permanent)fork.Game.TryGet(bear.Ref)!).Should().Be(2);
        Counters(bear).Should().Be(0, "the live game is unchanged");
        await game.ResolveAsync();
        Counters(bear).Should().Be(2);
    }

    // A game saved with the ability on the stack and restored gives the same counters as the game that went on.
    [Fact]
    public async Task ASaveWithTheAbilityOnTheStack_ReplaysToTheSameCounters()
    {
        const int seed = 350972447;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: [Self, "Forest", "Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]),
            new Seat(Battlefield: ["Grizzly Bears"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var beast = live.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Name == Self);
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Next(prompts.Reader);
            while (live.LiveStack.Count == 0)
            {
                GameCommand command = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                    : prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.ActivatableAbilities
                        .Any(action => action.PermanentInstanceId == beast.InstanceId) == true
                        ? new ActivateAbilityCommand(beast.InstanceId, Only(beast).Id) : SnapshotReplayTests.NextCommand(live, prompt);
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Next(prompts.Reader);
            }
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var actual = await Finish(live, prompts.Reader, prompt);

            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var replayPrompt = await Next(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;
            (await Finish(replay, replayPrompts.Reader, replayPrompt)).Should().Be(actual);
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Next(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<string> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            while (facade.LiveStack.Count != 0)
            {
                await facade.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Next(reader);
            }
            Counters(facade.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Name == Self))
                .Should().Be(1);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }
    }

    private static TestGame NewGame(int seats = 2)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains", "Plains", "Plains"]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static Permanent Put(TestGame game, Majik.Core.Players.Player player, string name) =>
        (Permanent)game.Place(player, name);

    private static ActivatedAbility Only(Permanent source) => source.Abilities.OfType<ActivatedAbility>().Single();

    private static ActivatedAbility Targeting(Permanent veteran) => veteran.Abilities.OfType<ActivatedAbility>().Last();

    private static ActivatedAbility CopyAbility(Permanent engine) => engine.Abilities.OfType<ActivatedAbility>().First();

    private static int Counters(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);
}
