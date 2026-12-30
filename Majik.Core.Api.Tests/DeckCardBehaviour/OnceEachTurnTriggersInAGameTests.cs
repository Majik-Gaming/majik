using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5770 — "This ability triggers only once each turn" (CR 603.2) is a limit on
/// the object's triggered ability, counted on the object itself: it starts over
/// with each turn, whoever's it is (CR 500.1), a new object has not used it
/// (CR 400.7), and a copy of the game carries the count. Tameshi, Reality
/// Architect is the card built on it, with its activated ability, whose cost
/// returns a land the player chooses (CR 601.2h).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class OnceEachTurnTriggersInAGameTests
{
    private const string Tameshi = "Tameshi, Reality Architect";
    private const int LibrarySize = 12;

    private static TestSeat Seat() => new(Deck: Enumerable.Repeat("Wastes", LibrarySize).ToArray());

    private static TestGame ThreeSeats() => new(alice: Seat(), bob: Seat(), carol: Seat());

    private static int Drawn(Player player) => LibrarySize - player.Zones.Library.GetCards().Count();

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static async Task Return(TestGame game, Permanent card)
    {
        game.Leave(card, ZoneType.Hand);
        await game.ResolveAsync();
    }

    private static void EnterAgain(TestGame game, Permanent card, Player under)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, under);
    }

    // ── Line 1: once each turn ──────────────────────────────────────────

    [Fact]
    [Validates(Tameshi, 1)]
    public async Task ItDrawsOnceEachTurn_AndAgainOnEveryPlayersTurn()
    {
        using var game = ThreeSeats();
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        Put(game, alice, Tameshi);
        var baubles = Enumerable.Range(0, 5).Select(_ => Put(game, alice, "Mishra's Bauble")).ToList();

        game.SetTurn(alice, turn: 1);
        await Return(game, baubles[0]);
        Drawn(alice).Should().Be(1);
        await Return(game, baubles[1]);
        Drawn(alice).Should().Be(1, "it triggers only once each turn");

        game.SetTurn(bob, turn: 2);
        await Return(game, baubles[2]);
        Drawn(alice).Should().Be(2, "Bob's turn is a new turn (CR 500.1)");

        game.SetTurn(carol, turn: 3);
        await Return(game, baubles[3]);
        Drawn(alice).Should().Be(3);

        game.SetTurn(alice, turn: 4);
        await Return(game, baubles[4]);
        Drawn(alice).Should().Be(4);
        Drawn(bob).Should().Be(0);
        Drawn(carol).Should().Be(0);
    }

    // Regression guard: held before #5770.
    [Fact]
    public async Task TwoNoncreaturesReturnedAtOnce_DrawOne_AndACreatureDrawsNothing()
    {
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var (alice, bob) = (game.Alice, game.Bob);
        Put(game, alice, Tameshi);
        var bears = Put(game, alice, "Grizzly Bears");
        Put(game, bob, "Mishra's Bauble");
        Put(game, bob, "Mishra's Bauble");
        var recall = game.Place(alice, "Hurkyl's Recall", ZoneType.Hand);
        game.SetTurn(alice);

        await Return(game, bears);
        Drawn(alice).Should().Be(0, "a creature is not a noncreature permanent");

        game.AddMana(alice, "1U");
        (await game.CastAsync(alice, recall, bob)).Should().BeTrue();
        await game.ResolveAsync();
        bob.Zones.Hand.GetCards().Count(c => c.Name == "Mishra's Bauble").Should().Be(2);
        Drawn(alice).Should().Be(1, "\"one or more\" returned at once is one trigger (CR 603.2c)");
    }

    [Fact]
    public async Task ANewObjectOfTameshi_HasNotTriggeredThisTurn()
    {
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var alice = game.Alice;
        var tameshi = Put(game, alice, Tameshi);
        var first = Put(game, alice, "Mishra's Bauble");
        var second = Put(game, alice, "Mishra's Bauble");
        game.SetTurn(alice);

        await Return(game, first);
        Drawn(alice).Should().Be(1);

        await Return(game, tameshi);
        EnterAgain(game, tameshi, alice);
        await game.ResolveAsync();
        await Return(game, second);

        Drawn(alice).Should().Be(2, "the object that returned is a new one (CR 400.7)");
    }

    // Regression guard: held before #5770.
    [Fact]
    public async Task ReturnedTogetherWithAnArtifact_AfterItDrew_ItDoesNotDrawAgain()
    {
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var alice = game.Alice;
        var tameshi = Put(game, alice, Tameshi);
        var first = Put(game, alice, "Mishra's Bauble");
        var second = Put(game, alice, "Mishra's Bauble");
        game.SetTurn(alice);
        await Return(game, first);
        Drawn(alice).Should().Be(1);

        using (game.Game.EnterScope())
        {
            await game.Services.Zones.MoveCardsToAsync(
                [new(tameshi, ZoneType.Hand), new(second, ZoneType.Hand)],
                ResolutionContext.For(alice, null, null, chosenTargets: null));
        }
        await game.ResolveAsync();

        tameshi.Zone.Should().Be(ZoneType.Hand);
        second.Zone.Should().Be(ZoneType.Hand);
        Drawn(alice).Should().Be(1, "the permanent that left with the artifact had already triggered (CR 603.10a)");
    }

    [Fact]
    public async Task AControlChangeAfterItDrew_GivesNoSecondDraw_AndTheNextTurnDrawsForTheNewController()
    {
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var (alice, bob) = (game.Alice, game.Bob);
        var tameshi = Put(game, alice, Tameshi);
        var baubles = Enumerable.Range(0, 3).Select(_ => Put(game, alice, "Mishra's Bauble")).ToList();
        game.SetTurn(bob);

        await Return(game, baubles[0]);
        Drawn(alice).Should().Be(1);

        using (game.Game.EnterScope()) tameshi.ChangeController(bob);
        await Return(game, baubles[1]);
        Drawn(alice).Should().Be(1, "it is the same object (CR 109.5)");
        Drawn(bob).Should().Be(0);

        game.SetTurn(alice, turn: 2);
        await Return(game, baubles[2]);
        Drawn(bob).Should().Be(1);
        Drawn(alice).Should().Be(1);
    }

    [Fact]
    public async Task ACopyOfTameshi_AndTheOriginal_EachDrawOnceEachTurn()
    {
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var (alice, bob) = (game.Alice, game.Bob);
        var original = Put(game, alice, Tameshi);
        var baubles = Enumerable.Range(0, 3).Select(_ => Put(game, alice, "Mishra's Bauble")).ToList();
        game.SetTurn(bob);
        game.Script(bob).QueueFromPile(original);
        var clone = (Permanent)await game.EnterAsync(bob, "Clone");
        game.Services.Effects.Compute(clone).Name.Should().Be(Tameshi);

        await Return(game, baubles[0]);
        Drawn(alice).Should().Be(1);
        Drawn(bob).Should().Be(1, "the copy has the ability, with a count of its own (CR 707.2)");

        await Return(game, baubles[1]);
        Drawn(alice).Should().Be(1);
        Drawn(bob).Should().Be(1);

        game.SetTurn(alice, turn: 2);
        await Return(game, baubles[2]);
        Drawn(alice).Should().Be(2);
        Drawn(bob).Should().Be(2);
    }

    // Regression guard: held before #5770.
    [Fact]
    public async Task TheTriggerStillResolves_WithTameshiGone()
    {
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var alice = game.Alice;
        var tameshi = Put(game, alice, Tameshi);
        var bauble = Put(game, alice, "Mishra's Bauble");
        game.SetTurn(alice);

        game.Leave(bauble, ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(alice);
        game.Services.Stack.GetAll().Should().ContainSingle();
        game.Leave(tameshi, ZoneType.Graveyard);
        await game.ResolveAsync();

        Drawn(alice).Should().Be(1, "the ability on the stack does not need its source (CR 113.7a)");
    }

    // Regression guard: held before #5770.
    [Fact]
    public async Task ItsControllerConcedingWithTheTriggerOnTheStack_DrawsNothing_AndTheGameGoesOn()
    {
        using var game = ThreeSeats();
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        Put(game, alice, Tameshi);
        var bauble = Put(game, alice, "Mishra's Bauble");
        game.SetTurn(alice);

        game.Leave(bauble, ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(alice);
        game.Services.Stack.GetAll().Should().ContainSingle();
        var conceded = game.Game.ConcedeWhenNextChecked(alice);
        await game.ResolveAsync();
        await conceded;

        alice.HasLost.Should().BeTrue();
        game.Services.Stack.GetAll().Should().BeEmpty("the ability left with its controller (CR 800.4a)");
        await game.RunTurnAsync(bob, turn: 2);
        Drawn(bob).Should().Be(1, "the game goes on with two seats");
        Drawn(carol).Should().Be(0);
    }

    // ── A copy of the game ──────────────────────────────────────────────

    [Fact]
    public async Task ACopyOfTheGame_CarriesTheUseAndStartsOverOnItsNextTurn()
    {
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var (alice, bob) = (game.Alice, game.Bob);
        Put(game, alice, Tameshi);
        var baubles = Enumerable.Range(0, 4).Select(_ => Put(game, alice, "Mishra's Bauble")).ToList();
        game.SetTurn(alice);
        await Return(game, baubles[0]);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var forkAlice = fork.State.PlayerFor(alice);
        var forkBaubles = baubles.Select(b => (Permanent)fork.State.CardMap[b.InstanceId]).ToList();
        using (fork.Game.EnterScope())
        {
            fork.Driver.SetPosition(forkAlice, 1, StepStateType.PreCombatMain);
            fork.Game.Services.Zones.MoveCard(forkBaubles[1], ZoneType.Battlefield, ZoneType.Hand, forkAlice);
            await fork.Driver.PriorityRoundAsync();
            Drawn(forkAlice).Should().Be(1, "the copy knows it has triggered this turn");

            fork.Driver.SetPosition(forkAlice, 2, StepStateType.PreCombatMain);
            fork.Game.Services.Zones.MoveCard(forkBaubles[2], ZoneType.Battlefield, ZoneType.Hand, forkAlice);
            await fork.Driver.PriorityRoundAsync();
            Drawn(forkAlice).Should().Be(2, "a later turn of the copy");
        }

        await Return(game, baubles[3]);
        Drawn(alice).Should().Be(1, "what the copy did is not the live game's");
    }

    [Fact]
    public async Task HostileInvestigator_InACopyOfTheGame_InvestigatesAgainOnALaterTurn()
    {
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var (alice, bob) = (game.Alice, game.Bob);
        var investigator = Put(game, alice, "Hostile Investigator");
        var cards = Enumerable.Range(0, 3).Select(_ => game.Place(bob, "Grizzly Bears", ZoneType.Hand)).ToList();
        game.SetTurn(alice);
        static int Clues(Player p) => p.Zones.Battlefield.GetCards().Count(c => c.Name == "Clue Token");

        await Discard(game, cards[0]);
        Clues(alice).Should().Be(1);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var forkAlice = fork.State.PlayerFor(alice);
        using (fork.Game.EnterScope())
        {
            fork.Driver.SetPosition(forkAlice, 1, StepStateType.PreCombatMain);
            await DiscardIn(fork, (Card)fork.State.CardMap[cards[1].InstanceId]);
            Clues(forkAlice).Should().Be(1, "once each turn");
            fork.Driver.SetPosition(forkAlice, 2, StepStateType.PreCombatMain);
            await DiscardIn(fork, (Card)fork.State.CardMap[cards[2].InstanceId]);
            Clues(forkAlice).Should().Be(2, "a later turn of the copy");
        }
        Clues(alice).Should().Be(1);

        static async Task Discard(TestGame table, Card card)
        {
            using var scope = table.Game.EnterScope();
            Primitives.Fx.DiscardCard(card.Owner!, card, wasCost: false, table.Services.EventBus);
            await table.ResolveAsync();
        }

        static async Task DiscardIn(SandboxGame copy, Card card)
        {
            Primitives.Fx.DiscardCard(card.Owner!, card, wasCost: false, copy.Bus);
            await copy.Driver.PriorityRoundAsync();
        }
    }

    [Fact]
    public async Task AFiringUndoneWithItsAction_GivesItsUseBack_SoItTriggersAgainThatTurn()
    {
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var (alice, bob) = (game.Alice, game.Bob);
        Put(game, alice, "Hostile Investigator");
        var cards = Enumerable.Range(0, 3).Select(_ => game.Place(bob, "Grizzly Bears", ZoneType.Hand)).ToList();
        game.SetTurn(alice);
        static int Clues(Player p) => p.Zones.Battlefield.GetCards().Count(c => c.Name == "Clue Token");
        var triggers = game.Services.Triggers;

        // The checkpoint a cancelled cast or activation returns to (PaidCosts).
        var undo = triggers.RememberForReversal();
        using (game.Game.EnterScope())
            Primitives.Fx.DiscardCard(bob, (Card)cards[0], wasCost: false, game.Services.EventBus);
        triggers.PendingCount.Should().Be(1, "the discard triggered it");
        undo([]);
        triggers.PendingCount.Should().Be(0, "no ability triggers from an undone action (CR 734.1)");

        await Discard(cards[1]);
        Clues(alice).Should().Be(1, "the undone firing used nothing, so the next discard triggers it");

        await Discard(cards[2]);
        Clues(alice).Should().Be(1, "it has now triggered this turn");

        async Task Discard(ICard card)
        {
            using (game.Game.EnterScope())
                Primitives.Fx.DiscardCard(bob, (Card)card, wasCost: false, game.Services.EventBus);
            await game.ResolveAsync();
        }
    }

    // ── Line 2: the chosen return ───────────────────────────────────────

    private static LiveTable ReanimationTable(string[] graveyard, params string[] also) => LiveTable.Create(
        new Seat(Battlefield: [Tameshi, "Plains", "Island", .. also], Graveyard: graveyard,
            Library: ["Wastes", "Wastes"]),
        new Seat());

    /// <summary>Alice activates Tameshi's ability at sorcery speed
    /// (CR 307.5), once.</summary>
    private static Task ActivateOnce(LiveTable t, ICard tameshi) =>
        t.RunAsync(t.InStep(StepStateType.PreCombatMain,
            () => new ActivateAbilityCommand(tameshi.InstanceId, Reanimation(tameshi).Id)));

    private static ActivatedAbility Reanimation(ICard tameshi) =>
        ((Card)tameshi).Abilities.OfType<ActivatedAbility>().Single(a => a.Costs.Count == 2);

    [Fact]
    [Validates(Tameshi, 2)]
    public async Task TheActivation_ReturnsTheLandThePlayerChooses_AndTargetsOnlyUpToX()
    {
        var t = ReanimationTable(["Mishra's Bauble", "Coldsteel Heart"]);
        var tameshi = t.In(t.Alice, ZoneType.Battlefield, Tameshi);
        var island = t.In(t.Alice, ZoneType.Battlefield, "Island");
        var plains = t.In(t.Alice, ZoneType.Battlefield, "Plains");
        var bauble = t.In(t.Alice, ZoneType.Graveyard, "Mishra's Bauble");
        var heart = t.In(t.Alice, ZoneType.Graveyard, "Coldsteel Heart");
        t.XAnswer = 0;
        List<Guid>? offered = null;
        t.ChoiceAnswer = prompt => prompt.ChoiceView is { } choice
            && prompt.Candidates?.Any(c => c.InstanceId == island.InstanceId) == true
            ? new ChoiceCommand(choice.Kind, [island.InstanceId])
            : null;
        t.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                offered = (prompt.Candidates ?? []).Select(c => c.InstanceId).ToList();
        };
        await ActivateOnce(t, tameshi);

        t.Problems.Should().BeEmpty();
        offered.Should().NotBeNull();
        offered.Should().Equal([bauble.InstanceId], "X = 0 does not reach a mana value 2 card (CR 601.2c)");
        island.Zone.Should().Be(ZoneType.Hand, "the player chose the Island (CR 601.2h)");
        plains.Zone.Should().Be(ZoneType.Battlefield);
        bauble.Zone.Should().Be(ZoneType.Battlefield);
        heart.Zone.Should().Be(ZoneType.Graveyard);
        t.Alice.Zones.Hand.GetCards().Should().HaveCount(2, "the returned land and the card drawn for it");
    }

    // Regression guard: held before #5770.
    [Fact]
    public async Task TheDrawForTheReturnedLand_IsOnTheStackAboveTheAbility()
    {
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var alice = game.Alice;
        var tameshi = Put(game, alice, Tameshi);
        Put(game, alice, "Plains");
        var bauble = game.Place(alice, "Mishra's Bauble", ZoneType.Graveyard);
        game.SetTurn(alice);
        game.AddMana(alice, "W");
        game.Script(alice).QueueX(0);

        (await game.ActivateAsync(alice, Reanimation(tameshi), bauble)).Should().BeTrue();
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(alice);

        var stack = game.Services.Stack.GetAll().ToList();
        stack.Should().HaveCount(2);
        game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>();
        await game.ResolveAsync();
        bauble.Zone.Should().Be(ZoneType.Battlefield);
        Drawn(alice).Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PaidLandStaysInHandWhenTheTargetLeaves_AndDrawUsesWhatTheLandWas(bool animated)
    {
        using var game = new TestGame(alice: Seat(), bob: Seat(), carol: Seat(), dave: Seat());
        var alice = game.Alice;
        var tameshi = Put(game, alice, Tameshi);
        var land = Put(game, alice, "Mutavault");
        var artifact = game.Place(alice, "Mind Stone", ZoneType.Graveyard);
        game.SetTurn(alice);
        if (animated)
        {
            game.AddMana(alice, "1");
            (await game.ActivateAsync(alice, land.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
            await game.ResolveAsync();
            land.HasType(CardType.Creature).Should().BeTrue();
        }

        game.AddMana(alice, "2W");
        game.Script(alice).QueueX(2);
        (await game.ActivateAsync(alice, Reanimation(tameshi), artifact)).Should().BeTrue();
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(artifact, ZoneType.Graveyard, ZoneType.Exile);
        await game.ResolveAsync();

        land.Zone.Should().Be(ZoneType.Hand);
        artifact.Zone.Should().Be(ZoneType.Exile);
        Drawn(alice).Should().Be(animated ? 0 : 1);
    }

    // Regression guard: held before #5770.
    [Fact]
    public async Task AReturnedAura_AsksForSomethingToEnchant()
    {
        var t = ReanimationTable(["Pacifism"], "Plains", "Plains");
        var tameshi = t.In(t.Alice, ZoneType.Battlefield, Tameshi);
        var pacifism = (Permanent)t.In(t.Alice, ZoneType.Graveyard, "Pacifism");
        t.XAnswer = 2;
        t.PreferTargets.Add(pacifism.InstanceId);
        t.PreferTargets.Add(tameshi.InstanceId);

        await ActivateOnce(t, tameshi);

        t.Problems.Should().BeEmpty();
        pacifism.Zone.Should().Be(ZoneType.Battlefield);
        pacifism.AttachedTo.Should().BeSameAs(tameshi, "it enters attached to something it can enchant (CR 303.4f)");
    }

    // Regression guard: held before #5770.
    [Fact]
    public async Task AReturnedAura_WithNothingToEnchant_StaysInTheGraveyard()
    {
        var t = ReanimationTable(["Utopia Sprawl"]);
        var tameshi = t.In(t.Alice, ZoneType.Battlefield, Tameshi);
        var sprawl = t.In(t.Alice, ZoneType.Graveyard, "Utopia Sprawl");
        t.XAnswer = 1;
        t.PreferTargets.Add(sprawl.InstanceId);

        await ActivateOnce(t, tameshi);

        t.Problems.Should().BeEmpty();
        sprawl.Zone.Should().Be(ZoneType.Graveyard, "there is no Forest it could enchant (CR 303.4g)");
    }

    [Theory]
    [InlineData("Quirion Ranger", "Forest", "Forest")]
    [InlineData("Wirewood Symbiote", "Llanowar Elves", "Elvish Mystic")]
    public async Task TheReturnCost_ReturnsTheOneThePlayerChooses(string name, string other, string chosen)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var source = Put(game, alice, name);
        var first = Put(game, alice, other);
        var second = Put(game, alice, chosen);
        game.SetTurn(alice);
        var offered = new List<object>();
        game.Script(alice).QueueChoice(options =>
        {
            offered.AddRange(options);
            return [second];
        });

        (await game.ActivateAsync(alice, source.Abilities.OfType<ActivatedAbility>().Single(), source)).Should().BeTrue();

        offered.Should().BeEquivalentTo(new object[] { first, second });
        second.Zone.Should().Be(ZoneType.Hand);
        first.Zone.Should().Be(ZoneType.Battlefield);
    }
}
