using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Whenever another permanent you control enters, if it wasn't put onto the battlefield with this ability, you may
/// put a permanent card with equal or lesser mana value from your hand onto the battlefield." Games of Kodama of the East
/// Tree, whose line is the pool's one of this shape.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class NotPutWithHandEntryInAGameTests
{
    internal const string Kodama = "Kodama of the East Tree";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = NotPutWithHandEntryPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task AllReadingsPutOneCardWithinTheEntrantsManaValue(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [MemberData(nameof(Readings))]
    public async Task RemovingTheAbilityOrChangingAWordOfItBreaksTheGame(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        Assert.True(await runner.KillsLineRemoval(reading));
        var mutations = runner.Mutations(reading).Cast<LineReading>().ToArray();
        Assert.NotEmpty(mutations);
        foreach (var mutant in mutations)
            Assert.True(await runner.Kills(reading, mutant), mutant.Parameters);
    }

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Fixture Source", "", 6, 6);
            if (frame is not null) definition.WithAbility(frame);
            game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
            return PlayPrincipal(game, game.Alice);
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            table.Put(card);
            return PlayPrincipal(game, table.You);
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("another permanent", "a permanent", StringComparison.Ordinal);
            yield return line.Replace("if it wasn't put onto the battlefield with this ability^ ", "", StringComparison.Ordinal);
            yield return line.Replace("equal or lesser", "lesser", StringComparison.Ordinal);
            yield return line.Replace("permanent card", "creature card", StringComparison.Ordinal);
        }
    }

    // A two-drop enters. A land and a two-drop are offered, a four-drop and an instant are not, and the put permanent does
    // not trigger the ability again.
    private static async Task PlayPrincipal(TestGame game, Player you)
    {
        var bears = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var forest = game.Place(you, "Forest", ZoneType.Hand);
        var tooLarge = game.Place(you, "Hill Giant", ZoneType.Hand);
        var instant = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        var offers = Offers(game, you, options => options.Contains(bears) ? bears : null);

        game.Enter(you, "Runeclaw Bear");
        await game.ResolveAsync();

        offers.Should().ContainSingle();
        offers[0].Should().Contain([bears, forest]).And.NotContain(tooLarge).And.NotContain(instant);
        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.Controller.Should().BeSameAs(you);
        forest.Zone.Should().Be(ZoneType.Hand);
        tooLarge.Zone.Should().Be(ZoneType.Hand);
    }

    // K1, CR 305.4. The land the ability puts is not played: the land play of the turn is still there.
    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheLandEntersWithoutBeingPlayedAtThreeSeats()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Carol;
        game.SetTurn(you);
        game.Place(you, Kodama);
        var forest = game.Place(you, "Forest", ZoneType.Hand);
        var island = game.Place(you, "Island", ZoneType.Hand);
        var theirs = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var offers = Offers(game, you, _ => forest);

        game.Enter(you, "Grizzly Bears");
        await game.ResolveAsync();
        (await game.ActAsync(you, new PriorityAction.PlayLand(island))).Should().BeTrue();

        offers.Should().ContainSingle().Which.Should().BeEquivalentTo([forest, island]);
        forest.Zone.Should().Be(ZoneType.Battlefield);
        island.Zone.Should().Be(ZoneType.Battlefield);
        theirs.Zone.Should().Be(ZoneType.Hand);
    }

    // K3. Two Kodamas, one a nonlegendary token copy: what one puts triggers the other only, and the chain ends when
    // nothing in hand is eligible.
    [Fact]
    public async Task EachOfTwoKodamasTriggersOnWhatTheOtherPut()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var kodama = (Permanent)game.Place(game.Alice, Kodama);
        var copy = CopyOf(game, kodama, game.Alice);
        game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(0));
        var cards = Enumerable.Range(0, 3).Select(_ => game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand)).ToArray();
        var asked = new List<ObjectRef>();
        var firing = new List<TriggeredAbility>();
        for (var i = 0; i < 6; i++)
            game.Script(game.Alice).QueueFromHand(options =>
            {
                asked.Add(((TriggeredAbility)game.Services.Stack.CurrentlyResolving!).SourceObject!.Value);
                return options[0];
            });

        game.Enter(game.Alice, "Runeclaw Bear");
        await game.ResolveAsync();

        cards.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
        // The Bear triggers both. Each of the two cards they put triggers the other one, which puts the third card or
        // finds the hand empty; the third triggers one more that finds nothing.
        asked.Should().HaveCount(3);
        asked.Take(2).Should().BeEquivalentTo([kodama.Ref, copy.Ref]);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // K4, CR 707.10. A second entry of the same firing on the stack is the same source's ability: neither put triggers
    // it again. The engine has no operation that copies a plain triggered ability, so the entry is pushed here.
    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ACopyOfTheTriggerPutsWithTheSameAbility()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.Place(game.Alice, Kodama);
        var first = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var second = game.Place(game.Alice, "Elvish Mystic", ZoneType.Hand);
        var offers = Offers(game, game.Alice, options => options[0], times: 4);
        game.Enter(game.Alice, "Runeclaw Bear");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        using (game.Game.EnterScope())
            game.Services.Stack.Push(game.Services.Stack.Top!);

        await game.ResolveAsync();

        offers.Should().HaveCount(2);
        first.Zone.Should().Be(ZoneType.Battlefield);
        second.Zone.Should().Be(ZoneType.Battlefield);
    }

    // K5, CR 400.7. Kodama leaves and returns with its trigger on the stack: it is another object, and what the old
    // trigger puts triggers it.
    [Fact]
    public async Task TheOldTriggersPutTriggersTheKodamaThatReturned()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var kodama = (Permanent)game.Place(game.Alice, Kodama);
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var next = game.Place(game.Alice, "Elvish Mystic", ZoneType.Hand);
        var offers = Offers(game, game.Alice, options => options[0], times: 3);
        game.Enter(game.Alice, "Runeclaw Bear");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var before = kodama.Ref;
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(kodama, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(kodama, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }
        kodama.Ref.Should().NotBe(before);

        await game.ResolveAsync();

        offers.Should().HaveCount(2);
        card.Zone.Should().Be(ZoneType.Battlefield);
        next.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 707.2. A permanent that becomes a copy of Kodama a second time has another ability than the one its first copy effect
    // gave it, on the same object: what the old trigger puts triggers it.
    [Fact]
    public async Task AnotherCopyEffectGivesAnotherAbility()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var kodama = (Permanent)game.Place(game.Bob, Kodama);
        var bear = (Permanent)game.Place(game.Alice, "Runeclaw Bear");
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var next = game.Place(game.Alice, "Elvish Mystic", ZoneType.Hand);
        var offers = Offers(game, game.Alice, options => options[0], times: 3);
        using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, bear, kodama);
        game.Enter(game.Alice, "Runeclaw Bear");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var before = bear.Ref;
        using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, bear, kodama);
        bear.Ref.Should().Be(before);

        await game.ResolveAsync();

        offers.Should().HaveCount(2);
        card.Zone.Should().Be(ZoneType.Battlefield);
        next.Zone.Should().Be(ZoneType.Battlefield);
    }

    // K6, CR 603.3a. Control changes with the trigger on the stack: its controller chooses from their own hand, the put is
    // still with this ability, and later entries follow the new controller.
    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task TheTriggerKeepsItsControllerWhenKodamaChangesHands()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var kodama = (Permanent)game.Place(game.Alice, Kodama);
        var yours = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var spare = game.Place(game.Alice, "Elvish Mystic", ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Llanowar Elves", ZoneType.Hand);
        var yourOffers = Offers(game, game.Alice, options => yours);
        var theirOffers = Offers(game, game.Bob, options => theirs);
        game.Enter(game.Alice, "Runeclaw Bear");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(kodama, game.Bob));

        await game.ResolveAsync();

        yours.Zone.Should().Be(ZoneType.Battlefield);
        yours.Controller.Should().BeSameAs(game.Alice);
        yourOffers.Should().ContainSingle();
        theirOffers.Should().BeEmpty("the card entered under the other player");

        game.Enter(game.Bob, "Runeclaw Bear");
        await game.ResolveAsync();

        theirOffers.Should().ContainSingle();
        theirs.Zone.Should().Be(ZoneType.Battlefield);
        spare.Zone.Should().Be(ZoneType.Hand);
    }

    // K7, CR 608.2h, 708.2a. The entrant is gone as the ability resolves: the bound is its last mana value.
    [Theory]
    [InlineData("plain", new[] { "Forest", "Grizzly Bears" })]
    [InlineData("copy", new[] { "Forest", "Grizzly Bears", "Hill Giant", "Craw Wurm" })]
    [InlineData("face-down", new[] { "Forest" })]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ADeadEntrantGivesItsLastManaValue(string entrant, string[] expected)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var wurm = (Permanent)game.Place(game.Bob, "Craw Wurm");
        game.Place(game.Alice, Kodama);
        foreach (var name in new[] { "Forest", "Grizzly Bears", "Hill Giant", "Craw Wurm", "Verdant Force" })
            game.Place(game.Alice, name, ZoneType.Hand);
        var offers = Offers(game, game.Alice, _ => null);
        Card arrived;
        if (entrant == "plain") arrived = game.Enter(game.Alice, "Runeclaw Bear");
        else if (entrant == "copy") arrived = CopyOf(game, wurm, game.Alice);
        else
        {
            using var scope = game.Game.EnterScope();
            arrived = ManifestEffect.Resolve(game.Alice, game.Services.Zones)!;
        }
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        ScenarioKit.Leave(game, arrived);

        await game.ResolveAsync();

        offers.Should().ContainSingle();
        offers[0].Select(card => card.Name).Should().BeEquivalentTo(expected);
    }

    // K10. A token that is no copy of anything with a cost gives 0; a token copy of a four-drop gives 4.
    [Theory]
    [InlineData("Forest", new[] { "Forest" })]
    [InlineData("Hill Giant", new[] { "Forest", "Grizzly Bears", "Hill Giant" })]
    public async Task ATokensManaValueBoundsTheCard(string copied, string[] expected)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var original = (Permanent)game.Place(game.Bob, copied);
        game.Place(game.Alice, Kodama);
        foreach (var name in new[] { "Forest", "Grizzly Bears", "Hill Giant", "Craw Wurm" })
            game.Place(game.Alice, name, ZoneType.Hand);
        var offers = Offers(game, game.Alice, _ => null);

        CopyOf(game, original, game.Alice);
        await game.ResolveAsync();

        offers.Should().ContainSingle();
        offers[0].Select(card => card.Name).Should().BeEquivalentTo(expected);
    }

    // K11, CR 603.6a. Permanents that enter together each give a trigger with their own bound, Kodama's own entry none.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryPermanentEnteringTogetherGivesItsOwnTrigger(bool kodamaAmongThem)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        string[] names = ["Forest", "Elvish Mystic", "Grizzly Bears", "Hill Giant", "Craw Wurm"];
        var entrants = names.Select(name => game.Place(game.Alice, name, ZoneType.Graveyard)).ToList();
        if (kodamaAmongThem) entrants.Add(game.Place(game.Alice, Kodama, ZoneType.Graveyard));
        else game.Place(game.Alice, Kodama);
        game.Place(game.Alice, "Island", ZoneType.Hand);
        var bounds = new List<int>();
        for (var i = 0; i < 8; i++)
            game.Script(game.Alice).QueueFromHand(_ =>
            {
                var firing = (TriggeredAbility)game.Services.Stack.CurrentlyResolving!;
                bounds.Add(((Permanent)firing.TriggeringObject!.Card).GetEffectiveManaValue());
                return null;
            });

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo(entrants.Select(card => new ZoneMove(card, ZoneType.Battlefield, game.Alice)).ToArray());
        await game.ResolveAsync();

        bounds.Should().BeEquivalentTo([0, 1, 2, 4, 6]);
    }

    // K12. Whose control the permanent enters under decides, not who puts it there.
    [Fact]
    public async Task OnlyAPermanentUnderYourControlTriggers()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.Place(game.Alice, Kodama);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var offers = Offers(game, game.Alice, _ => null, times: 2);
        game.Enter(game.Bob, "Runeclaw Bear");
        await game.ResolveAsync();
        offers.Should().BeEmpty();

        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(theirs, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();

        offers.Should().ContainSingle();
    }

    // K13, CR 614.6, 616.1. A replacement modifies the put: the stamp stays with the move it modifies, and a move that no
    // longer enters triggers nothing.
    [Theory]
    [InlineData("tapped", ZoneType.Battlefield)]
    [InlineData("exiled", ZoneType.Exile)]
    [InlineData("prevented", ZoneType.Hand)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task AReplacedPutKeepsItsAbilityOrDoesNotEnter(string replacement, ZoneType ends)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.Place(game.Alice, Kodama);
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var other = game.Place(game.Alice, "Elvish Mystic", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Battlefield,
            (move, _) => replacement switch
            {
                "tapped" => move with { EntersTapped = true },
                "exiled" => move with { ToZone = ZoneType.Exile },
                _ => null,
            }));
        var offers = Offers(game, game.Alice, options => card, times: 3);

        game.Enter(game.Alice, "Runeclaw Bear");
        await game.ResolveAsync();

        offers.Should().ContainSingle();
        card.Zone.Should().Be(ends);
        if (replacement == "tapped") ((Permanent)card).IsTapped.Should().BeTrue();
        other.Zone.Should().Be(ZoneType.Hand);
    }

    // K13, CR 707.2. The card put enters as a copy: it was still put with this ability.
    [Fact]
    public async Task APutThatEntersAsACopyDoesNotTrigger()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.Place(game.Alice, Kodama);
        var giant = game.Place(game.Bob, "Hill Giant");
        var clone = game.Place(game.Alice, "Clone", ZoneType.Hand);
        var other = game.Place(game.Alice, "Elvish Mystic", ZoneType.Hand);
        var offers = Offers(game, game.Alice, options => options.Contains(clone) ? clone : null, times: 3);
        game.Script(game.Alice).QueueFromPile(giant);

        game.Enter(game.Alice, "Craw Wurm");
        await game.ResolveAsync();

        offers.Should().ContainSingle();
        clone.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Effects.Compute((Permanent)clone).Name.Should().Be("Hill Giant");
        other.Zone.Should().Be(ZoneType.Hand);
    }

    // K14. Another ability's put is not stamped, and a later entry of a card Kodama put is its own entry.
    [Fact]
    public async Task AnotherAbilitysPutAndALaterEntryBothTrigger()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.Place(game.Alice, Kodama);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var offers = Offers(game, game.Alice, options => options.Contains(forest) ? forest : null, times: 4);
        game.Enter(game.Alice, "Runeclaw Bear");
        await game.ResolveAsync();
        forest.Zone.Should().Be(ZoneType.Battlefield);
        offers.Should().ContainSingle();

        var island = game.Place(game.Alice, "Island", ZoneType.Hand);
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(forest, ZoneType.Battlefield, ZoneType.Hand);
            game.Services.Zones.MoveCard(forest, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        }
        await game.ResolveAsync();

        offers.Should().HaveCount(2);
        offers[1].Should().Equal(island);
    }

    // K15, CR 113.7a. Kodama leaves before resolution: the trigger still resolves. With nothing eligible there is no
    // prompt, and a decline puts nothing.
    [Fact]
    public async Task TheTriggerResolvesWithoutItsSourceAndAsksOnlyWhenACardIsEligible()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var kodama = (Permanent)game.Place(game.Alice, Kodama);
        game.Place(game.Alice, "Craw Wurm", ZoneType.Hand);
        var offers = Offers(game, game.Alice, _ => null, times: 3);
        game.Enter(game.Alice, "Runeclaw Bear");
        await game.ResolveAsync();
        offers.Should().BeEmpty();

        var forest = game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.Enter(game.Alice, "Grizzly Bears");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        ScenarioKit.Leave(game, kodama);
        await game.ResolveAsync();

        offers.Should().ContainSingle().Which.Should().Equal(forest);
        forest.Zone.Should().Be(ZoneType.Hand);
    }

    // K16, CR 603.3b. Two players' Kodamas trigger together: they go on the stack in turn order, so the second player's
    // resolves first.
    [Fact]
    public async Task TwoPlayersTriggersAreAskedInTurnOrder()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library, atLeast: 4);
        var bob = game.Players[1];
        game.Place(game.Alice, Kodama);
        game.Place(bob, Kodama);
        var mine = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var theirs = game.Place(bob, "Island", ZoneType.Hand);
        var order = new List<Player>();
        game.Script(game.Alice).QueueFromHand(_ => { order.Add(game.Alice); return mine; });
        game.Script(bob).QueueFromHand(_ => { order.Add(bob); return theirs; });
        var entrants = new[] { game.Alice, bob }.Select(player => game.Place(player, "Grizzly Bears", ZoneType.Graveyard)).ToArray();

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([
                new ZoneMove(entrants[0], ZoneType.Battlefield, game.Alice),
                new ZoneMove(entrants[1], ZoneType.Battlefield, bob)]);
        await game.ResolveAsync();

        order.Should().Equal(bob, game.Alice);
        mine.Zone.Should().Be(ZoneType.Battlefield);
        theirs.Zone.Should().Be(ZoneType.Battlefield);
    }

    // K16, CR 800.4a. The chooser concedes at the prompt: nothing enters and the game goes on.
    [Fact]
    public async Task AChooserWhoConcedesAtThePromptPutsNothing()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Forest", "Island"], Battlefield: [Kodama]), new Seat(), new Seat(), new Seat());
        var played = table.In(table.Alice, ZoneType.Hand, "Forest");
        var card = table.In(table.Alice, ZoneType.Hand, "Island");
        var moves = new List<CardMovedEvent>();
        table.Facade.EventBus.Subscribe<CardMovedEvent>(moves.Add);
        Task? concession = null;
        table.CancelPrompt = prompt =>
        {
            if (concession is not null || prompt.ChoiceOptions?.Any(option => option.Id == card.InstanceId) != true) return false;
            concession = table.Facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(_ => table.AliceTurn && table.IsMain && played.Zone == ZoneType.Hand
            ? new PlayLandCommand(played.InstanceId) : null);

        concession.Should().NotBeNull("Kodama asks for the hand card");
        await concession!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        table.Alice.HasLost.Should().BeTrue();
        table.Bob.HasLost.Should().BeFalse();
        moves.Should().NotContain(move => ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Battlefield);
    }

    // K17. A copy of the game resolves the trigger without changing the live one, and its put does not trigger there either.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AForkResolvesTheTriggerAsTheOriginalDoes(bool stacked, bool tokenCopy)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        game.SetTurn(game.Alice);
        if (tokenCopy) CopyOf(game, (Permanent)game.Place(game.Bob, Kodama), game.Alice);
        else game.Place(game.Alice, Kodama);
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Place(game.Alice, "Elvish Mystic", ZoneType.Hand);
        game.Enter(game.Alice, "Runeclaw Bear");
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        ScriptedAgent? choosing = null;
        var fork = SandboxGame.From(game.Game.Players, new GameRandom(19), player =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            if (player.Id == game.Alice.Id) choosing = script;
            return script;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var copied = fork.State.CardMap[card.InstanceId];
        var asked = 0;
        for (var i = 0; i < 3; i++)
            choosing!.QueueFromHand(_ => { asked++; return copied; });
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();

        copied.Zone.Should().Be(ZoneType.Battlefield);
        card.Zone.Should().Be(ZoneType.Hand);
        asked.Should().Be(1);

        var offers = Offers(game, game.Alice, _ => card, times: 3);
        await game.ResolveAsync();
        offers.Should().ContainSingle();
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    // K17. Saved at the prompt, the game replays to the same place and the same result (CR 400.2: the hand stays private).
    [Fact]
    public async Task ASaveAtThePromptReplaysToTheSameGame()
    {
        const int seed = 350782395;
        static GameFacade Table() => LiveTable.Create(
            new Seat(Hand: ["Forest", "Island"], Battlefield: [Kodama]), new Seat(), new Seat(), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Table();
        foreach (var seat in live.Seats) live.GetStateFor(seat.Id);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(seed));
        var played = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Forest");
        var put = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Island");
        var offer = await Next(prompts);
        while (offer.ChoiceView?.Kind != "PickOne")
        {
            var command = SnapshotReplayTests.NextCommand(live, offer);
            if (offer.ExpectedKinds.Contains(nameof(PlayLandCommand)) && offer.PlayerId == live.Alice.Id && played.Zone == ZoneType.Hand
                && live.CurrentPhase == StepStateType.PreCombatMain)
                command = new PlayLandCommand(played.InstanceId);
            offer = await Answer(live, prompts, offer, command);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Table, facade =>
        {
            foreach (var seat in facade.Seats) facade.GetStateFor(seat.Id);
            facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt));
        }).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;

        Assert.Equal(await Choose(live, prompts, offer), await Choose(replay, replayPrompts, restored));

        async Task<string> Choose(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            Assert.Equal(facade.Alice.Id, prompt.PlayerId);
            Assert.Contains(prompt.ChoiceOptions!, option => option.Id == put.InstanceId);
            await Answer(facade, queue, prompt, new ChoiceCommand(prompt.ChoiceView!.Kind, [put.InstanceId]));
            Assert.Contains(facade.Alice.Zones.Battlefield.CardsView, card => card.InstanceId == put.InstanceId);
            Assert.Equal(0, facade.Triggers.PendingCount);
            Assert.Empty(facade.LiveStack.GetAll());
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    // What the hand offers each time the player is asked.
    private static List<IReadOnlyList<ICard>> Offers(TestGame game, Player player, Func<IReadOnlyList<ICard>, ICard?> pick,
        int times = 1)
    {
        var offers = new List<IReadOnlyList<ICard>>();
        for (var i = 0; i < times; i++)
            game.Script(player).QueueFromHand(options =>
            {
                offers.Add(options.ToArray());
                return pick(options);
            });
        return offers;
    }

    private static Permanent CopyOf(TestGame game, Permanent original, Player player)
    {
        using var scope = game.Game.EnterScope();
        return TokenFactory.CreateCopies(original, player, 1, game.Services.Zones,
            new CopyExceptions(RemoveSupertypes: [CardSupertype.Legendary])).Single();
    }
}
