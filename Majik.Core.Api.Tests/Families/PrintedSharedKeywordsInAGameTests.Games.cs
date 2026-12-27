using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PrintedSharedKeywordsInAGameTests
{
    [Fact]
    public void UnsupportedKeywordAndGraveyardDonorAreNamedInTheRefusal()
    {
        var repo = EmbeddedCardRepository.Shared;
        var effort = repo.GetByName(Effort)!;
        var text = effort.OracleText!.Replace("fear, first strike", "ward, first strike", StringComparison.Ordinal);
        var unknown = new CardEntity { Name = "Fixture", Layout = "normal", TypeLine = "Enchantment", ManaCost = "{2}{W}{W}", OracleText = text };
        Assert.Contains(DefinitionGenerator.Generate(unknown).Refusals, refusal => refusal.Contains("'ward'", StringComparison.Ordinal));

        var graveyard = repo.GetByName(Bleeding)!;
        Assert.Contains(DefinitionGenerator.Generate(graveyard).Refusals,
            refusal => refusal.Contains("requires battlefield donors", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task EveryStepTriggersBeforeAnyoneHasAKeyword(int seats, bool combat)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var step = combat ? StepStateType.BeginningOfCombat : StepStateType.Upkeep;
        var source = (Permanent)game.Place(game.Alice, combat ? Odric : Effort);
        var recipient = (Permanent)game.Place(game.Alice, "Grizzly Bears");

        foreach (var active in game.Players)
        {
            game.SetTurn(active);
            var observed = 0;
            for (var occurrence = 0; occurrence < 2; occurrence++)
            {
                game.Script(active).QueuePriorityAt(step, _ =>
                {
                    Assert.Same(source, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
                    observed++;
                    return PriorityAction.Pass;
                });
                await game.BeginStepAsync(step);
                Assert.False(recipient.HasEffectiveKeyword("Flying"));
            }
            Assert.Equal(2, observed);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task TwoFiringsReadTheirOwnBoardsAfterOneSourceIsStolenAndTheOtherLeaves(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var first = (Permanent)game.Place(game.Alice, Effort);
        var second = (Permanent)game.Place(game.Alice, Effort);
        second.ChangeController(game.Bob);
        var alice = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bob = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var incoming = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var suppressed = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        game.Place(game.Bob, "Silver Knight");
        game.SetTurn(game.Players[^1]);
        game.Script(game.Players[^1]).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            Assert.Equal(2, game.Services.Stack.Count);
            game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(incoming, "Flying"));
            game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(suppressed));
            game.Leave(first, ZoneType.Exile);
            second.ChangeController(game.Alice);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.True(alice.HasEffectiveKeyword("Flying"));
        Assert.False(alice.HasEffectiveKeyword("Trample"));
        Assert.False(alice.HasEffectiveKeyword("First strike"));
        Assert.True(bob.HasEffectiveKeyword("First strike"));
        Assert.False(bob.HasEffectiveKeyword("Flying"));

        game.Leave(alice, ZoneType.Exile);
        game.Services.Zones.MoveCard(alice, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        Assert.False(alice.HasEffectiveKeyword("Flying"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStackCopyKeepsItsOwnControllerAfterTheSourceLeaves(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var source = (Permanent)game.Place(game.Alice, Effort);
        var originalRecipient = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var copyRecipient = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Wind Drake");
        game.Place(game.Bob, "Silver Knight");
        game.SetTurn(game.Players[^1]);
        game.Script(game.Players[^1]).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            var stack = game.Services.Stack;
            var original = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
            game.Leave(source, ZoneType.Exile);
            var copy = OntoTheStack.CopyTriggeredMode(stack, original, game.Bob, game.Services.EventBus);
            Assert.Same(game.Bob, copy.Controller);
            Assert.Equal(2, stack.Count);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.True(originalRecipient.HasEffectiveKeyword("Flying"));
        Assert.False(originalRecipient.HasEffectiveKeyword("First strike"));
        Assert.True(copyRecipient.HasEffectiveKeyword("First strike"));
        Assert.False(copyRecipient.HasEffectiveKeyword("Flying"));
    }

    [Fact]
    public async Task ADepartingOwnersStolenCreatureCannotDonate()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        game.Place(game.Alice, Effort);
        var recipient = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var donor = (Permanent)game.Place(game.Carol, "Wind Drake");
        donor.ChangeController(game.Alice);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.Upkeep, _context =>
        {
            Assert.Equal(1, game.Services.Stack.Count);
            _ = game.Game.ConcedeWhenNextChecked(game.Carol);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.True(game.Carol.HasLost);
        Assert.False(recipient.HasEffectiveKeyword("Flying"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ForksWithTheFiringWaitingUseTheirOwnDonors(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.Place(game.Alice, Effort);
        var donor = (Permanent)game.Place(game.Alice, "Wind Drake");
        var recipient = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        SandboxGame? fork = null;
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            fork = SandboxGame.From(game.Players, new GameRandom(95), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            Assert.True(fork.State.IsComplete);
            Assert.Equal(1, fork.Game.Services.Stack.Count);
            Assert.False(recipient.HasEffectiveKeyword("Flying"));
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.NotNull(fork);
        using (fork.Driver.Open())
        {
            ((Permanent)fork.State.CardMap[donor.InstanceId]).ChangeController(fork.Game.Players[1]);
            await fork.Driver.PriorityRoundAsync();
        }
        Assert.False(((Permanent)fork.State.CardMap[recipient.InstanceId]).HasEffectiveKeyword("Flying"));
        Assert.True(recipient.HasEffectiveKeyword("Flying"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingAndReplayingAtUpkeepRestoresTheWaitingFiring(int seats)
    {
        const int seed = 9602;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var game = table.Facade;
        table.KeepOpeningHands = true;
        GameSnapshot? saved = null;
        string? state = null;
        table.Observe = _ =>
        {
            if (saved is not null || game.CurrentPhase != StepStateType.Upkeep || game.LiveStack.Top is not TriggeredAbility) return;
            saved = game.SaveSnapshot();
            state = StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        };
        await table.RunAsync(_ => null, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal(state, StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));

        var offer = await NextPrompt();
        while (prompts.Reader.TryRead(out var newer)) offer = newer;
        while (replay.CurrentPhase == StepStateType.Upkeep)
        {
            var pass = SnapshotReplayTests.NextCommand(replay, offer) with { PlayerId = offer.PlayerId };
            await replay.SubmitAsync(pass).WaitAsync(HangGuard.Bound);
            offer = await NextPrompt();
        }
        var recipient = Assert.Single(replay.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.Name == "Grizzly Bears");
        Assert.True(recipient.HasEffectiveKeyword("Flying"));

        Task<PromptDto> NextPrompt() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        LiveTable Position()
        {
            var alice = new Seat(Battlefield: [Effort, "Grizzly Bears", "Wind Drake"]);
            return seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        }
    }
}
