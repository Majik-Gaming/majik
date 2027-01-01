using System.Text.Json;
using System.Threading.Channels;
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
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Project 350919877 slice 2: "When [this] enters, dies, attacks or deals combat damage to a player, create
/// [creature tokens]." (CR 603.6a, 603.6c, 508.3a, 510.2, 111.2).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class SelfTriggerCreatureTokenInAGameTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string TriggerFamily = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = SelfTriggerCreatureTokenRow.Name;
    private const string Aeronaut = "Aspiring Aeronaut";
    private const string Thrinax = "Sprouting Thrinax";
    private const string Darling = "Darling of the Masses";
    private const string Captain = "Precinct Captain";
    private const string Titan = "Grave Titan";
    private const string Queen = "Hornet Queen";
    private const string Witness = "Hunted Witness";
    private const string Wurm = "Symbiotic Wurm";

    // CR 603.6a, 400.7: cast, returned from a graveyard, and exiled and returned, one trigger each.
    [Fact]
    public async Task EveryEntryTriggersOnce()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var card = (Permanent)await ScenarioKit.Cast(game, game.Alice, Aeronaut, "UUUU");
        await game.ResolveAsync();
        Assert.Single(Tokens(game.Alice));

        foreach (var (zone, total) in new[] { (ZoneType.Graveyard, 2), (ZoneType.Exile, 3) })
        {
            game.Leave(card, zone);
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, zone, ZoneType.Battlefield, game.Alice);
            await game.ResolveAsync();
            Assert.Equal(total, Tokens(game.Alice).Count());
        }
    }

    // CR 603.2: the entry and each attack.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntersOrAttacksTriggersForEachEvent(int seats)
    {
        using var game = Seats(seats);
        var titan = (Permanent)game.Enter(game.Alice, Titan);
        await game.ResolveAsync();
        Assert.Equal(2, Tokens(game.Alice).Count());
        await Attack(game, (titan, game.Bob));
        Assert.Equal(4, Tokens(game.Alice).Count());
        Assert.All(game.Players.Skip(1), seat => Assert.Empty(Tokens(seat)));
    }

    // CR 603.3b, 603.10a: two sources that die together under two players, the active player's ability put on the stack first.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(TriggerFamily, Scenario.ThreeSeats, Partition = Partition)]
    public async Task SourcesThatDieTogetherTriggerForEachControllerInTurnOrder(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var wurm = (Permanent)game.Place(game.Alice, Wurm);
        var witness = (Permanent)game.Place(game.Players[^1], Witness);
        DiesDrawProof.Kill(game, wurm, witness);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Same(game.Players[^1], game.Services.Stack.Top!.Controller);
        await game.ResolveAsync();
        Assert.Equal(7, Tokens(game.Alice).Count());
        Assert.Single(Tokens(game.Players[^1]));
    }

    // CR 113.7a, 603.3a.
    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Hand)]
    [ProvesFamily(TriggerFamily, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ASourceThatLeftWithTheTriggerWaitingStillMakesItsToken(ZoneType to)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var card = (Permanent)game.Enter(game.Alice, Aeronaut);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.False(game.Services.Stack.IsEmpty);
        game.Leave(card, to);
        await game.ResolveAsync();
        Assert.Single(Tokens(game.Alice));
    }

    // CR 603.10a, 108.3, 109.5: the controller it last had gets the tokens.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(TriggerFamily, Scenario.ControlChange, Partition = Partition)]
    public async Task TheLastControllerOfADyingSourceGetsTheTokens(int seats)
    {
        using var game = Seats(seats);
        var thrinax = (Permanent)game.Place(game.Alice, Thrinax);
        thrinax.ChangeController(game.Players[^1]);
        DiesDrawProof.Kill(game, thrinax);
        await game.ResolveAsync();
        Assert.Equal(3, Tokens(game.Players[^1]).Count());
        Assert.Empty(Tokens(game.Alice));
    }

    // CR 700.4, 614.6, 111.7: exile is no death, and a token that is a copy dies.
    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.Copy, Partition = Partition)]
    public async Task AnExiledSourceMakesNothing_AndATokenCopyThatDiesMakesItsTokens()
    {
        using var game = new TestGame();
        var thrinax = (Permanent)game.Place(game.Alice, Thrinax);
        var copy = Assert.Single(TokenFactory.CreateCopies(thrinax, game.Bob, zones: game.Services.Zones));
        game.Leave(thrinax, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Empty(Tokens(game.Alice));

        DiesDrawProof.Kill(game, copy);
        await game.ResolveAsync();
        Assert.Equal(3, Tokens(game.Bob).Count());
        Assert.Empty(Tokens(game.Alice));
    }

    // CR 603.10a, 613.1f: a source with no abilities as it leaves has no trigger.
    [Theory]
    [InlineData(Thrinax)]
    [InlineData(Darling)]
    public async Task ASourceThatLostItsAbilitiesMakesNothing(string name)
    {
        using var game = Seats(2);
        var card = (Permanent)game.Place(game.Alice, name);
        using (game.Game.EnterScope()) game.Services.Effects.Register(AbilityEffects.LoseAll(card));
        if (name == Thrinax) DiesDrawProof.Kill(game, card);
        else await Attack(game, (card, game.Bob));
        await game.ResolveAsync();
        Assert.Empty(Tokens(game.Alice));
    }

    // CR 510.2, 603.2: each hit of a double striker.
    [Fact]
    public async Task ADoubleStrikerMakesATokenForEachHit_AndPreventedDamageNone()
    {
        using var game = Seats(2);
        var captain = (Permanent)game.Place(game.Alice, Captain);
        using (game.Game.EnterScope())
            game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(captain, "Double strike"));
        await Attack(game, (captain, game.Bob));
        Assert.Equal(2, Tokens(game.Alice).Count());

        using var prevented = Seats(2);
        var other = (Permanent)prevented.Place(prevented.Alice, Captain);
        prevented.Services.Replacements.Register(new TurnDamageShield());
        await Attack(prevented, (other, prevented.Bob));
        Assert.Equal(20, prevented.Bob.LifeTotal);
        Assert.Empty(Tokens(prevented.Alice));
    }

    // CR 508.3a, 510.2: an attack on a planeswalker is an attack and no damage to a player; two opponents are two events.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APlaneswalkerAndAnotherOpponentAreAttackedAsTheWordsSay(int seats)
    {
        using var game = Seats(seats);
        var walker = game.Place(game.Bob, "Jace Beleren");
        var captain = (Permanent)game.Place(game.Alice, Captain);
        var darling = (Permanent)game.Place(game.Alice, Darling);
        await Attack(game, (captain, walker), (darling, walker));
        Assert.Equal("Citizen Token", Assert.Single(Tokens(game.Alice)).Name);

        using var split = Seats(seats);
        var one = (Permanent)split.Place(split.Alice, Captain);
        var two = (Permanent)split.Place(split.Alice, "Drider");
        await Attack(split, (one, split.Bob), (two, split.Players[^1]));
        Assert.Equal(2, Tokens(split.Alice).Count());
    }

    // CR 614.1a, 111.4.
    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.Replacement, Partition = Partition)]
    public async Task ADoublerDoublesTheTokens()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.Enter(game.Alice, Queen);
        await game.ResolveAsync();
        Assert.Equal(8, Tokens(game.Alice).Count());
    }

    // CR 800.4a.
    [Fact]
    public async Task AConcessionAtFourSeatsRemovesTheWaitingAbility()
    {
        using var game = Seats(4);
        game.SetTurn(game.Alice);
        var carol = game.Players[2];
        game.Enter(carol, Aeronaut);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        _ = game.Game.ConcedeWhenNextChecked(carol);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        Assert.All(game.Players, seat => Assert.Empty(Tokens(seat)));
    }

    // A fork, and a fork of the fork, each carry the waiting trigger and leave the game they came from alone.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForkAndAForkOfTheForkCarryTheWaitingTrigger(int seats)
    {
        using var live = Seats(seats);
        live.SetTurn(live.Alice);
        live.Enter(live.Alice, Aeronaut);
        var first = Fork(live.Players, live.Services.Stack, live.Services.TurnState);
        var second = Fork(first.Game.Players, first.Game.Services.Stack, live.Services.TurnState);
        foreach (var fork in new[] { second, first })
        {
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
            Assert.Single(Tokens(fork.Game.Players[0]));
        }

        Assert.Empty(Tokens(live.Alice));
        await live.ResolveAsync();
        Assert.Single(Tokens(live.Alice));
    }

    // A game saved with the trigger waiting comes back with it waiting, and plays on to the same position.
    [Fact]
    public async Task AGameSavedWithTheTriggerWaitingPlaysOnTheSame()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(350919877));
        var table = SavedPosition();
        table.KeepOpeningHands = true;
        using var facade = table.Facade;
        var aeronaut = table.In(table.Alice, ZoneType.Hand, Aeronaut);
        GameSnapshot? snapshot = null;
        string? expected = null;
        table.Observe = prompt =>
        {
            if (snapshot is null && aeronaut.Zone == ZoneType.Battlefield && table.StackCount == 1)
                snapshot = facade.SaveSnapshot();
            else if (snapshot is not null && expected is null && table.StackCount == 0)
                expected = Position(facade);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(aeronaut)), maxTurns: 1);
        Assert.Empty(table.Problems);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(snapshot)))!;

        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(350919877));
        using var restored = await GameFacade.FromSnapshot(saved, () => SavedPosition().Facade,
            fresh => fresh.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt)), stop.Token).WaitAsync(HangGuard.Bound);
        try
        {
            Assert.IsAssignableFrom<ITriggeredAbility>(restored.LiveStack.Top);
            Assert.Empty(Tokens(restored.Alice));
            var next = await Next();
            while (prompts.Reader.TryRead(out var later)) next = later;
            while (restored.LiveStack.Count != 0)
            {
                await restored.SubmitAsync(new PassPriorityCommand { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
                next = await Next();
            }

            Assert.Equal("Thopter Token", Assert.Single(Tokens(restored.Alice)).Name);
            Assert.Equal(Assert.IsType<string>(expected), Position(restored));
        }
        finally
        {
            await stop.CancelAsync();
        }

        Task<PromptDto> Next() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static string Position(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
    }

    private static LiveTable SavedPosition() => LiveTable.Create(
        new Seat(Hand: [Aeronaut], Battlefield: ["Island", "Island", "Island", "Island"]), new Seat());

    // Each is a different event, a condition, a choice or a count these games do not play.
    [Theory]
    [InlineData("When this creature enters, if you control an artifact, create three 1/1 red Goblin creature tokens.")]
    [InlineData("Raid — When this creature enters, create three 1/1 red Goblin creature tokens.")]
    [InlineData("When this creature enters, you may create three 1/1 red Goblin creature tokens.")]
    [InlineData("When this creature enters, create eleven 1/1 red Goblin creature tokens.")]
    [InlineData("When this creature enters, create a 1/1 red Goblin creature token that's tapped and attacking.")]
    [InlineData("When this creature enters, create a tapped 1/1 red Goblin creature token.")]
    [InlineData("Whenever this creature attacks, create a tapped 1/1 red Goblin creature token.")]
    [InlineData("Whenever another creature you control enters, create three 1/1 red Goblin creature tokens.")]
    [InlineData("When this creature enters, create three 1/1 red Goblin creature tokens. It has \"This token can't block.\"")]
    public void EveryOtherFrameIsNotProved(string text)
    {
        var card = new CardEntity { Name = "Probe", TypeLine = "Creature", OracleText = text };
        Assert.Null(new TriggeredLineFamily().Read(card, text));
    }

    [Fact]
    public void AnnouncedXOnOwnEntryIsProvedByTheWatchedEventPartition()
    {
        const string text = "When this creature enters, create X 1/1 red Goblin creature tokens.";
        var card = new CardEntity { Name = "Probe", TypeLine = "Creature", OracleText = text, ManaCost = "{X}{R}" };
        Assert.NotNull(new TriggeredLineFamily().Read(card, text));
        var frame = Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(text, card, out _));
        Assert.Equal(QuantityDef.AnnouncedX, Assert.IsType<EffectDef.CreateCreatureTokens>(frame.Effect).Count);
        Assert.Equal("watched-event", TriggeredLineFamily.ProofOf(frame)?.Name);
        Assert.False(SelfTriggerCreatureTokenRow.Matches(frame));
    }

    // The readers make none of these today; the partition claims none if one ever does.
    [Fact]
    public void AFrameTheseGamesDoNotPlayIsNotProved()
    {
        var made = new EffectDef.CreateCreatureTokens(new QuantityDef.Fixed(3), 1, 1, ManaColor.Red,
            Seq.Of(CardSubtype.Goblin), default);
        TriggeredAbilityDef Entry(EffectDef effect) => new(new TriggerDef.EntersSelf("this creature"), effect);

        Assert.True(SelfTriggerCreatureTokenRow.Matches(Entry(made)));
        Assert.False(SelfTriggerCreatureTokenRow.Matches(Entry(made with { Count = new QuantityDef.Fixed(11) })));
        Assert.False(SelfTriggerCreatureTokenRow.Matches(Entry(made) with { Optional = true }));
        Assert.False(SelfTriggerCreatureTokenRow.Matches(Entry(made with
        {
            Abilities = Seq.Of<FrameDef>(Entry(made)),
        })));
    }

    // Lines the older proofs of the family read keep their partition, and the Spider of an entry has the reach of its own.
    [Theory]
    [InlineData("When this creature enters, create a 1/1 green Saproling creature token.", TriggeredLineFamily.Enters)]
    [InlineData("When this creature dies, create two 1/1 white Spirit creature tokens with flying.", TriggeredLineFamily.Dies)]
    [InlineData("When this creature dies, create a tapped 1/1 red Goblin creature token.", TriggeredLineFamily.Dies)]
    public void ALineProvedBeforeKeepsItsPartition(string text, string partition)
    {
        var card = new CardEntity { Name = "Probe", TypeLine = "Creature", OracleText = text };
        Assert.StartsWith(partition + ";", new TriggeredLineFamily().Read(card, text)!.Parameters, StringComparison.Ordinal);
    }

    private static TestGame Seats(int seats) =>
        seats == 2 ? new TestGame(alice: new(Deck: ScenarioKit.Library))
            : new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new(), dave: new());

    private static IEnumerable<Permanent> Tokens(Player seat) =>
        seat.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken);

    private static SandboxGame Fork(IReadOnlyList<Player> players, Majik.Core.Stack.Stack stack, TurnState turn) =>
        SandboxGame.From(players, new GameRandom(17), _ => new ScriptedAgent { PlainAnswers = true }, stack, turn,
            EmbeddedCardRepository.Shared);

    private static async Task Attack(TestGame game, params (Permanent Attacker, object Defender)[] attacks)
    {
        foreach (var (attacker, _) in attacks) attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([.. attacks.Select(a => new AttackerDeclaration(a.Attacker, a.Defender))]));
        await game.RunTurnAsync(game.Alice);
    }
}
