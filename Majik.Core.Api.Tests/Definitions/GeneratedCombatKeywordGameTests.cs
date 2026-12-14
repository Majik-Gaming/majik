using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using AttackerDeclaration = Majik.Core.Players.Agents.AttackerDeclaration;
using BlockerDeclaration = Majik.Core.Players.Agents.BlockerDeclaration;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// #5887 — the combat-keyword cards the generator wrote a definition for, where the family's per-card games do not
/// go: a copy (CR 707.2), a control change (CR 109.5), three seats, a player who concedes in combat (CR 800.4a), a
/// new object (CR 400.7), the bot's copy of the game and a saved game. Each card here is built by its definition.
/// </summary>
[Trait("NotAGuard", "games of eight named cards; it reads the pool only through the family's per-card games")]
public sealed class GeneratedCombatKeywordGameTests
{
    private const string Menace = "Mek'leth Berserker";

    /// <summary>Generated cards that print all eleven keywords between them.</summary>
    public static TheoryData<string, Variant> Scenarios()
    {
        string[] cards =
        [
            "Bird Maiden", "Mugato", Menace, "Sickbay Orderly", "Ambush Party", "Ridgetop Raptor", "Crash of Rhinos",
            "Wall of Granite",
        ];
        var data = new TheoryData<string, Variant>();
        foreach (var card in cards)
        foreach (var variant in new[] { Variant.ControlChange, Variant.Copy, Variant.ThreeSeats })
            data.Add(card, variant);
        return data;
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    [ExpectsContainedFault]
    public async Task AGeneratedCard_ShowsItsKeywords_WhenTakenCopiedOrBesideAThirdSeat(string name, Variant variant)
    {
        Defined(name);

        await CombatKeywordLinesInAGameTests.PlaysCard(name, variant);
    }

    [Fact]
    public async Task AGeneratedCreatureExiledAndReturned_IsANewObjectWithItsKeywords()
    {
        using var game = new TestGame();
        var mugato = (Permanent)game.Place(game.Alice, "Mugato");
        var incarnation = mugato.ZoneChangeCount;
        game.Leave(mugato, ZoneType.Exile);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(mugato, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        mugato.ZoneChangeCount.Should().BeGreaterThan(incarnation, "it is a new object (CR 400.7)");
        mugato.Definition.Should().BeSameAs(Defined("Mugato"));

        // Reach lets it block the flyer, and deathtouch makes 6 damage lethal to the 8/7 (CR 702.17b, 702.2b).
        var sphinx = (Permanent)game.Place(game.Bob, "Goliath Sphinx");
        game.SetTurn(game.Bob);
        var blocks = game.Record<CreatureBlocksEvent>();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(sphinx, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new BlockerDeclaration(mugato, sphinx)]));
        game.Place(game.Bob, "Wastes", ZoneType.Library);
        await game.RunTurnAsync(game.Bob);

        blocks.Should().ContainSingle(b => ReferenceEquals(b.Blocker, mugato) && ReferenceEquals(b.BlockedAttacker, sphinx));
        sphinx.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [ExpectsContainedFault]
    public async Task AGeneratedMenaceCreatureAttackingTheThirdSeat_IsBlockedOnlyByTwo(int blockers)
    {
        Defined(Menace);
        using var game = ThreeSeats();
        var berserker = (Permanent)game.Place(game.Alice, Menace);
        var bears = Enumerable.Range(0, blockers)
            .Select(_ => (Permanent)game.Place(game.Carol, "Grizzly Bears")).ToList();
        var blocks = game.Record<CreatureBlocksEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(berserker, game.Carol)]));
        game.Script(game.Carol).QueueBlockers(new BlockPlan([.. bears.Select(b => new BlockerDeclaration(b, berserker))]));

        await game.RunTurnAsync(game.Alice);

        // CR 702.111b — one creature cannot block it: then the 4 damage is Carol's, and no other seat's.
        blocks.Count.Should().Be(blockers == 1 ? 0 : 2);
        game.Carol.LifeTotal.Should().Be(blockers == 1 ? 16 : 20);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task APlayerAttackedByAGeneratedCreatureConcedes_AndItsDamageGoesNowhereElse()
    {
        Defined(Menace);
        using var game = ThreeSeats();
        var berserker = (Permanent)game.Place(game.Alice, Menace);
        var damage = game.Record<CombatDamageDealtEvent>();
        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(berserker, game.Carol)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.Game.Leave(game.Carol, LeaveReason.Conceded);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        attacks.Should().ContainSingle(a => ReferenceEquals(a.Attacker, berserker) && ReferenceEquals(a.DefendingPlayer, game.Carol));
        game.Carol.HasLost.Should().BeTrue();
        damage.Should().BeEmpty("CR 800.4e — the player it attacked has left");
        game.Bob.LifeTotal.Should().Be(20);
        berserker.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ExpectsContainedFault]
    public async Task TheBotsCopyOfAGame_HasTheSameDefinition_AndPlaysTheKeyword()
    {
        using var game = new TestGame();
        var berserker = (Permanent)game.Place(game.Alice, Menace);
        game.Place(game.Bob, "Grizzly Bears");

        var agents = new Dictionary<Majik.Core.Players.Player, ScriptedAgent>();
        var fork = SandboxGame.From(game.Players, new GameRandom(1),
            seat => agents[seat] = new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);

        var copy = (Permanent)fork.State.CardMap[berserker.InstanceId];
        copy.Definition!.DefinitionKey.Should().Be(Defined(Menace).DefinitionKey);
        using (fork.Driver.Open())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            var bob = fork.State.PlayerFor(game.Bob);
            var bears = bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single();
            agents[alice].QueueAttackers(new CombatPlan([new AttackerDeclaration(copy, bob)]));
            agents[bob].QueueBlockers(new BlockPlan([new BlockerDeclaration(bears, copy)]));
            alice.Zones.Library.GetCards().Should().BeEmpty();
            fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
            await fork.Driver.RunTurnAsync(alice, 1);
            bob.LifeTotal.Should().Be(16, "the lone blocker is refused: the copy has menace (CR 702.111b)");
        }
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task ASavedAttackByAGeneratedCreature_IsRebuiltWithTheSameDefinition()
    {
        GameFacade Position() => LiveTable.Create(new Seat(Battlefield: [Menace]), new Seat()).Facade;
        using var original = Position();
        var berserker = original.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == Menace);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        using var stop = new CancellationTokenSource();
        try
        {
            await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, ct: stop.Token, rng: new GameRandom(5887))
                .WaitAsync(HangGuard.Bound);
            var declared = false;
            while (true)
            {
                var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (declared && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) break;
                GameCommand answer;
                if (prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)))
                {
                    declared = true;
                    answer = new DeclareAttackersCommand([new AttackerDeclarationDto(berserker.InstanceId, original.Bob.Id)]);
                }
                else answer = SnapshotReplayTests.NextCommand(original, prompt);
                await original.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            }

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
            using var rebuilt = await GameFacade.FromSnapshot(saved, Position, ct: stop.Token).WaitAsync(HangGuard.Bound);
            var again = rebuilt.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == Menace);

            again.Definition.Should().BeSameAs(Defined(Menace));
            again.IsTapped.Should().BeTrue("the saved attack is replayed");
        }
        finally
        {
            await stop.CancelAsync();
        }
    }

    // The card's definition: without one the card is built from its text and these games would prove nothing new.
    private static Definitions.CardDefinition Defined(string name)
    {
        var definition = NamedCardFactory.DefinitionOf(name);
        definition.Should().NotBeNull($"{name} has a generated definition");
        return definition!;
    }

    private static TestGame ThreeSeats()
    {
        var deck = new TestSeat(Deck: ["Wastes", "Wastes", "Wastes"]);
        return new TestGame(deck, deck, deck);
    }
}
