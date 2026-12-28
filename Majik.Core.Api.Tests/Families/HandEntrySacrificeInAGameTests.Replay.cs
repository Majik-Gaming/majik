using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntrySacrificeInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheBotsAttackWithTheEntrantAndKeepVanillaCreaturesOnAnOpponentsTurn(int seats, bool shipped)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var source = game.Place(you, "Sneak Attack");
        var entrant = game.Place(you, "Hill Giant", ZoneType.Hand);
        var activation = Assert.IsType<ActivatedAbility>(Assert.Single(source.Abilities.OfType<IActivatedAbility>()));
        game.SetAgent(you, shipped ? BotSeat.Create(you, "Default", 407, "heuristic") : new HeuristicBotAgent());
        game.SetTurn(game.Bob);
        game.AddMana(you, "R");
        Assert.False(activation.WouldChangeAnythingNow(game.Context(you)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, entrant.Zone);
        Assert.Equal(1, you.ManaPool.Red);

        game.SetTurn(you);
        Assert.True(activation.WouldChangeAnythingNow(game.Context(you)));
        await game.ResolveAsync();
        Assert.True(entrant.IsPresentOnBattlefield);
        var attacks = game.Record<CreatureAttacksEvent>();
        await game.RunTurnAsync(you);
        Assert.Same(entrant, Assert.Single(attacks).Attacker);
        Assert.Equal(ZoneType.Graveyard, entrant.Zone);
    }

    [Theory]
    [InlineData("Sneak Attack", "Llanowar Elves", 1, true, false, false)]
    [InlineData("Sneak Attack", "Llanowar Elves", 1, false, true, false)]
    [InlineData("Sneak Attack", "Hill Giant", 1, false, true, false)]
    [InlineData("Sneak Attack", "Hill Giant", 1, false, false, true)]
    [InlineData("Sneak Attack", "Hill Giant", 4, false, false, false)]
    [InlineData("Arms Race", "Ornithopter", 4, true, false, false)]
    [InlineData("Arms Race", "Sol Ring", 4, true, false, false)]
    [InlineData("Planebound Accomplice", "Chandra, Torch of Defiance", 1, true, false, false)]
    [InlineData("Planebound Accomplice", "Chandra, Torch of Defiance", 1, false, false, true)]
    [InlineData("Planebound Accomplice", "Chandra, Torch of Defiance", 4, false, false, false)]
    public async Task TheShippedBotGivesUpACardOnlyForWhatItDoesThisTurn(string name, string card, int mountains,
        bool opponentsTurn, bool blocker, bool gives)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        ((Permanent)game.Place(you, name)).ClearSummoningSickness();
        for (var i = 0; i < mountains; i++) game.Place(you, "Mountain");
        if (blocker) game.Place(game.Bob, "Grizzly Bears");
        var held = game.Place(you, card, ZoneType.Hand);
        game.SetAgent(you, BotSeat.Create(you, "Default", 407, "heuristic"));
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        await game.RunTurnAsync(opponentsTurn ? game.Bob : you);

        Assert.Equal(gives ? 1 : 0, sacrifices.Count);
        Assert.Equal(gives ? ZoneType.Graveyard : mountains == 4 && !opponentsTurn ? ZoneType.Battlefield : ZoneType.Hand, held.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AWaitingSacrificeForkUsesTheForksEntrant(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var source = game.Place(you, "Sneak Attack");
        var entrant = game.Place(you, "Hill Giant", ZoneType.Hand);
        await Activate(game, source, entrant);
        game.Leave(source, ZoneType.Exile);

        var fork = SandboxGame.From(game.Players, new GameRandom(359), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        var copied = fork.State.CardMap[entrant.InstanceId];
        var delayed = Assert.IsType<DelayedTriggeredAbility>(Assert.Single(fork.Game.Services.Triggers.WaitingOrDelayed));
        Assert.IsType<TriggerProgram.NextEndStepSacrificeProgram>(delayed.Program);
        Assert.Same(copied, Assert.Single(delayed.About.StillThere));
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(fork.State.PlayerFor(you), 1, StepStateType.PostCombatMain);
            fork.Driver.BeginStep(StepStateType.End);
            await fork.Driver.PriorityRoundAsync();
        }
        Assert.Equal(ZoneType.Graveyard, copied.Zone);
        Assert.True(entrant.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2, true, false)]
    [InlineData(4, false, false)]
    [InlineData(4, true, true)]
    public async Task ReplayThroughTheEndStepKeepsTheChoiceAndTheWaitingSacrifice(int seats, bool take, bool afterEntry)
    {
        const int seed = 35949;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        GameSnapshot? saved = null;

        table.ChoiceAnswer = prompt => IsEntry(prompt) ? Answer(prompt, true) : null;
        table.Observe = prompt =>
        {
            if (afterEntry
                    ? live.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>().Any()
                    : IsEntry(prompt))
                saved ??= live.SaveSnapshot();
        };
        var source = table.In(table.Alice, ZoneType.Battlefield, "Sneak Attack");
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, ability.Id)));
        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Graveyard, table.In(table.Alice, ZoneType.Graveyard, "Grizzly Bears").Zone);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(saved)))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        if (afterEntry)
        {
            var waiting = Assert.IsType<DelayedTriggeredAbility>(Assert.Single(replay.Triggers.WaitingOrDelayed));
            Assert.IsType<TriggerProgram.NextEndStepSacrificeProgram>(waiting.Program);
            Assert.Same(Assert.Single(replay.Alice.Zones.Battlefield.CardsView, c => c.Name == "Grizzly Bears"),
                Assert.Single(waiting.About.StillThere));
        }
        else
        {
            var question = await Next();
            Assert.True(IsEntry(question));
            await replay.SubmitAsync(Answer(question, take) with { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        for (var pass = 0; ; pass++)
        {
            var prompt = await Next();
            if (replay.CurrentPhase == StepStateType.End && replay.LiveStack.Top is null
                && (!take || replay.Alice.Zones.Graveyard.CardsView.Any(card => card.Name == "Grizzly Bears"))) break;
            Assert.True(pass < 100);
            GameCommand command = prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)) ? new DeclareAttackersCommand([])
                : prompt.ExpectedKinds.Contains(nameof(DeclareBlockersCommand)) ? new DeclareBlockersCommand([])
                : new PassPriorityCommand();
            await replay.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        Assert.Contains((take ? replay.Alice.Zones.Graveyard : replay.Alice.Zones.Hand).CardsView,
            card => card.Name == "Grizzly Bears");

        LiveTable Position()
        {
            var mine = new Seat(Hand: ["Grizzly Bears"], Battlefield: ["Sneak Attack", "Mountain"]);
            var foe = new Seat();
            var result = seats == 2 ? LiveTable.Create(mine, foe) : LiveTable.Create(mine, foe, foe, foe);
            result.Seed = seed;
            result.KeepOpeningHands = true;
            return result;
        }

        async Task<PromptDto> Next()
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var next)) prompt = next;
            return prompt;
        }

        static bool IsEntry(PromptDto prompt) => prompt.ChoiceView is not null
            && prompt.Label?.Contains("That creature gains haste", StringComparison.Ordinal) == true;
        static ChoiceCommand Answer(PromptDto prompt, bool choose) =>
            new(prompt.ChoiceView!.Kind, choose ? [Assert.Single(prompt.ChoiceOptions!, option => option.Label == "Grizzly Bears").Id] : []);
    }
}
