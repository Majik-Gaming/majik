using System.Collections.Frozen;
using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(CastTokenOrCountersLineFamily.FamilyName)]
public sealed class PrimevalBountyInAGameTests
{
    private const string Bounty = "Primeval Bounty";
    private const string Bello = "Bello, Bard of the Brambles";
    private const string ArtifactCreature = "Ornithopter";
    private const string Artifact = "Mind Stone";
    private const string Bear = "Grizzly Bears";

    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;
    public static bool Selects(CardEntity card) => card.Name == Bounty;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStrictCommanderGameInstallsAllThreePrintedTriggers(int seats)
    {
        var seat = new TestSeat(Deck: [Bounty, .. Enumerable.Repeat("Forest", 98)], Commanders: [Bello]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var source = (Permanent)you.Zones.Library.CardsView.Single(card => card.Name == Bounty);
        game.Services.Zones.MoveCard(source, ZoneType.Library, ZoneType.Hand);
        game.AddMana(you, "5G");
        Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.Definition.Should().NotBeNull();

        // An artifact creature and an artifact spell take opposite branches.
        var target = (Permanent)await ScenarioKit.Cast(game, you, ArtifactCreature, "");
        var creatureSpell = Assert.IsType<Spell>(game.Services.Stack.Top);
        var created = await StackTrigger(game, you, source);
        game.Services.Stack.GetAll().Should().Equal(creatureSpell, created);
        await game.ResolveAsync();
        Beasts(you, 1);
        Counters(target).Should().Be(0);

        var other = game.Place(game.Alice, Bear);
        await ScenarioKit.Cast(game, you, Artifact, "2");
        await StackTrigger(game, you, source, target);
        await game.ResolveAsync();
        Counters(target).Should().Be(3);
        Counters((Permanent)other).Should().Be(0);
        Beasts(you, 1);

        game.Enter(game.Alice, "Forest");
        game.Services.Triggers.PendingCount.Should().Be(0);
        var life = you.LifeTotal;
        var land = game.Place(you, "Forest", ZoneType.Hand);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(land)));
        await StackTrigger(game, you, source);
        await game.ResolveAsync();
        you.LifeTotal.Should().Be(life + 3);
        game.Alice.LifeTotal.Should().Be(40);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task ACounteredCreatureSpellStillMakesTheBeast(bool doubles, int expected)
    {
        using var game = new TestGame(carol: new());
        var source = Put(game, game.Alice, Bounty);
        if (doubles) game.Place(game.Alice, "Doubling Season");
        var card = await ScenarioKit.Cast(game, game.Alice, Bear, "1G");
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        await StackTrigger(game, game.Alice, source);
        await ScenarioKit.Cast(game, game.Carol, "Counterspell", "UU", spell);
        game.Leave(source, ZoneType.Graveyard);
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
        card.Zone.Should().Be(ZoneType.Graveyard);
        Beasts(game.Alice, 0);

        await game.ResolveAsync();
        Beasts(game.Alice, expected);
        Beasts(game.Carol, 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStackedCounterTriggerKeepsItsControllerAndChecksTheTargetsCurrentControl(bool stealTarget)
    {
        using var game = FourSeats();
        var alice = game.Alice;
        var source = Put(game, alice, Bounty);
        var target = Put(game, alice, Bear);
        var other = Put(game, game.Bob, Bear);
        await ScenarioKit.Cast(game, alice, Artifact, "2");
        await StackTrigger(game, alice, source, target);

        source.ChangeController(game.Carol);
        if (stealTarget) target.ChangeController(game.Players[3]);
        await game.ResolveAsync();

        Counters(target).Should().Be(stealTarget ? 0 : 3);
        Counters(other).Should().Be(0);
        var next = Put(game, game.Carol, ArtifactCreature);
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, ArtifactCreature, "");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Bob, Artifact, "2");
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        Beasts(game.Bob, 0);
        Counters(other).Should().Be(0);

        game.SetTurn(game.Carol);
        await ScenarioKit.Cast(game, game.Carol, Artifact, "2");
        await StackTrigger(game, game.Carol, source, next);
        await game.ResolveAsync();
        Counters(next).Should().Be(3);
    }

    [Fact]
    public async Task BelloLetsTheBountyTargetItselfAndTheCountersSurviveTheAnimation()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Bello);
        var source = Put(game, you, Bounty);
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeTrue();
        await ScenarioKit.Cast(game, you, Artifact, "2");
        await StackTrigger(game, you, source, source);
        await game.ResolveAsync();

        Counters(source).Should().Be(3);
        game.SetTurn(game.Bob, turn: 2);
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeFalse();
        Counters(source).Should().Be(3);
        game.SetTurn(you, turn: 3);
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeTrue();
        Counters(source).Should().Be(3);
    }

    [Fact]
    public async Task ACopyHasAllThreeAbilities_AndTwoSimultaneousLandsGiveItsControllerSixLife()
    {
        using var game = FourSeats(bob: new TestSeat(Deck: ["Forest", "Swamp", "Island"]));
        var original = Put(game, game.Alice, Bounty);
        var bob = game.Bob;
        var copy = (Permanent)TokenFactory.CreateCopies(original, bob, zones: game.Services.Zones).Single();
        game.SetTurn(bob);
        var target = (Permanent)await ScenarioKit.Cast(game, bob, ArtifactCreature, "");
        await StackTrigger(game, bob, copy);
        await game.ResolveAsync();
        // The Bounty copy is an enchantment token, so the sole creature token is the Beast.
        Beasts(bob, 1);
        Beasts(game.Alice, 0);

        var landCountsAtAnnouncement = new List<int>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { Program: TriggerProgram.FrameProgram { Frame.When: TriggerDef.ObjectEnters } } firing
                && ReferenceEquals(firing.Source, copy))
                landCountsAtAnnouncement.Add(bob.Zones.Battlefield.CardsView.Count(card => card.HasType(CardType.Land)));
        });
        game.Script(bob).QueueLibraryPick(offered => offered[0]);
        game.Script(bob).QueueLibraryPick(offered => offered[0]);
        await ScenarioKit.Cast(game, bob, "Explosive Vegetation", "3G");
        await StackTrigger(game, bob, copy, target);
        await game.ResolveAsync();

        Counters(target).Should().Be(3);
        bob.Zones.Battlefield.CardsView.Where(card => card.HasType(CardType.Land)).Should()
            .HaveCount(2).And.OnlyContain(card => ((Permanent)card).IsTapped);
        landCountsAtAnnouncement.Should().Equal(2, 2);
        bob.LifeTotal.Should().Be(26);
        game.Alice.LifeTotal.Should().Be(20);
        game.Carol.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingOrStackedCounterFiringKeepsItsSourceAndTargetInNestedForks(bool stacked)
    {
        using var game = FourSeats();
        var you = game.Players[3];
        game.SetTurn(you);
        var source = Put(game, you, Bounty);
        var target = Put(game, you, Bear);
        _ = Put(game, game.Bob, Bear);
        await ScenarioKit.Cast(game, you, Artifact, "2");
        if (stacked) await StackTrigger(game, you, source, target);

        var first = Fork(game.Game);
        var chooser = new ScriptedAgent { PlainAnswers = true };
        var child = Fork(first.Game, player => player.Id == you.Id ? chooser : new ScriptedAgent { PlainAnswers = true });
        child.State.IsComplete.Should().BeTrue();
        var services = child.Game.Services;
        var firing = (TriggeredAbility)(stacked ? services.Stack.Top! : services.Triggers.WaitingOrDelayed.Single());
        firing.Source.Should().BeSameAs(child.State.CardMap[source.InstanceId]);
        firing.SourceObject.Should().Be(source.Ref);
        firing.Controller.Should().BeSameAs(child.State.PlayerFor(first.State.PlayerFor(you)));
        var childTarget = (Permanent)child.State.CardMap[target.InstanceId];
        if (stacked) firing.ChosenTargets.SelectMany(slot => slot).Should().Equal(childTarget);
        else chooser.QueueTargets([childTarget]);
        using (child.UncheckedDriver.Open()) await child.UncheckedDriver.PriorityRoundAsync();

        Counters(childTarget).Should().Be(3);
        Counters((Permanent)first.State.CardMap[target.InstanceId]).Should().Be(0);
        Counters(target).Should().Be(0);

        static SandboxGame Fork(Majik.Core.Game.Game source, Func<Player, IPlayerAgent>? agents = null) =>
            SandboxGame.From(source.Players, new GameRandom(349284762), agents ?? (_ => new ScriptedAgent { PlainAnswers = true }),
                source.Services.Stack, source.Services.TurnState, source.Services.Cards);
    }

    [Fact]
    public async Task FourSeatReplayRestoresTheStackedTargetAndFiringController()
    {
        static LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(349284762));
            return LiveTable.Create(new Seat(Hand: [Artifact], Battlefield: [Bounty, Bear, "Forest", "Forest"]),
                new Seat(Battlefield: [Bear]), new Seat(), new Seat());
        }

        var live = Position();
        using var facade = live.Facade;
        live.KeepOpeningHands = true;
        var target = live.In(live.Alice, ZoneType.Battlefield, Bear);
        var opponent = live.In(live.Bob, ZoneType.Battlefield, Bear);
        var artifact = live.In(live.Alice, ZoneType.Hand, Artifact);
        GameSnapshot? save = null;
        string? state = null;
        var cast = false;
        live.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            {
                prompt.PlayerId.Should().Be(live.Alice.Id);
                prompt.Candidates!.Select(card => card.InstanceId).Should().ContainSingle().Which.Should().Be(target.InstanceId);
            }
            if (save is not null || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || facade.LiveStack.Top is not TriggeredAbility) return;
            save = facade.SaveSnapshot();
            state = Fingerprint(facade);
        };

        await live.RunAsync(_ =>
        {
            if (cast || facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            cast = true;
            return LiveTable.Cast(artifact);
        });
        live.Problems.Should().BeEmpty();
        Counters((Permanent)target).Should().Be(3);
        Counters((Permanent)opponent).Should().Be(0);
        save.Should().NotBeNull();

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Fingerprint(replay).Should().Be(state);
        var restored = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        restored.Controller.Should().BeSameAs(replay.Alice);
        var restoredTarget = Assert.IsAssignableFrom<ICard>(Assert.Single(Assert.Single(restored.ChosenTargets)));
        restoredTarget.InstanceId.Should().Be(target.InstanceId);

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static TestGame FourSeats(TestSeat? bob = null) => new(bob: bob, carol: new(), dave: new());
    private static Permanent Put(TestGame game, Player player, string card) => (Permanent)game.Place(player, card);
    private static int Counters(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);

    private static void Beasts(Player controller, int count)
    {
        var tokens = controller.Zones.Battlefield.CardsView.OfType<Creature>().Where(card => card.IsToken).ToArray();
        tokens.Should().HaveCount(count);
        foreach (var token in tokens)
        {
            token.Controller.Should().BeSameAs(controller);
            CurrentCharacteristics.Types(token).Should().Equal(CardType.Creature);
            token.HasSubtype(CardSubtype.Beast).Should().BeTrue();
            token.GetEffectiveColors().Should().Equal(ManaColor.Green);
            (token.Power, token.Toughness).Should().Be((3, 3));
        }
    }

    private static async Task<TriggeredAbility> StackTrigger(TestGame game, Player player, Permanent source,
        Permanent? target = null)
    {
        var waiting = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0)));
        waiting.SourceObject.Should().Be(source.Ref);
        waiting.Controller.Should().BeSameAs(player);
        if (target is not null) game.Script(player).QueueTargets([target]);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(player,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context(player));
        var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        trigger.SourceObject.Should().Be(source.Ref);
        trigger.Controller.Should().BeSameAs(player);
        if (target is not null) trigger.ChosenTargets.SelectMany(slot => slot).Should().Equal(target);
        return trigger;
    }
}
