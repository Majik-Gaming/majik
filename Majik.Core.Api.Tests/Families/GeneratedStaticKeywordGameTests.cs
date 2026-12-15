using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardData.Defined.Generated;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class GeneratedStaticKeywordGameTests
{
    private const string Bearer = StaticKeywordTargetingTests.Bearer;
    private const string Growth = "Giant Growth";
    private static readonly TargetSpec Target = TargetSpec.Target("target creature");

    [Fact]
    public void ForkingAGeneratedBearerKeepsTheMarkerAndIsolatesControl()
    {
        using var parent = new TestGame();
        var bearer = (Permanent)parent.Place(parent.Alice, Bearer);
        PrintedDefinition(bearer);
        var copy = SandboxGame.From(parent.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true }, parent.Services.Stack, parent.Services.TurnState);
        var you = copy.Game.Players[0];
        var opponent = copy.Game.Players[1];
        using (copy.Driver.Open())
        {
            var copied = FindBearer(you);
            copy.Game.Services.Effects.Register(ControlEffects.Gain(copied, opponent));
            copied.PrintedBuild.Should().BeSameAs(bearer.PrintedBuild);
            Choices(copy.Driver.ContextFor(you)).Should().BeEmpty();
            Choices(copy.Driver.ContextFor(opponent)).Should().Equal(copied);
        }

        Choices(parent.Context(parent.Alice)).Should().Equal(bearer);
        Choices(parent.Context(parent.Bob)).Should().BeEmpty();
    }

    [Fact]
    public async Task SavingAtPriorityReplaysAGeneratedBearersPendingTarget()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(5945));
        using var original = Position();
        using var cancel = new CancellationTokenSource();
        var originalPrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(prompt => originalPrompts.Writer.TryWrite(prompt));
        var subject = FindBearer(original.Alice);
        var growth = original.Alice.Zones.Hand.GetCards().Single(card => card.Name == Growth);
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(1), ct: cancel.Token);
        var pending = await Read(originalPrompts.Reader);
        while (growth.Zone != ZoneType.Stack || pending.LegalActions is null)
        {
            GameCommand command = pending switch
            {
                _ when Expects<MulliganCommand>(pending) => new MulliganCommand(Keep: true),
                _ when Expects<ChooseTargetsCommand>(pending) => new ChooseTargetsCommand([subject.InstanceId]),
                _ when Expects<ChooseManaCommand>(pending) => new ChooseManaCommand([]),
                _ when pending.PlayerId == original.Alice.Id && pending.LegalActions?.CastableCardIds.Contains(growth.InstanceId) == true =>
                    LiveTable.Cast(growth),
                _ => new PassPriorityCommand(),
            };
            await original.SubmitAsync(command with { PlayerId = pending.PlayerId });
            pending = await Read(originalPrompts.Reader);
        }

        AssertChoices(original);
        var pendingFingerprint = Fingerprint(original);
        var json = JsonSerializer.Serialize(original.SaveSnapshot());
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(json)!;
        await Resolve(original, originalPrompts.Reader, pending);
        subject.GetEffectivePower().Should().Be(7);
        var resolvedFingerprint = Fingerprint(original);

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(5945));
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = FindBearer(replay.Alice);
        PrintedDefinition(restored).Should().Be(PrintedDefinition(subject));
        AssertChoices(replay);
        Fingerprint(replay).Should().Be(pendingFingerprint);

        var restoredPrompt = await Read(prompts.Reader);
        while (prompts.Reader.TryRead(out var next)) restoredPrompt = next;
        await Resolve(replay, prompts.Reader, restoredPrompt);
        restored.GetEffectivePower().Should().Be(7);
        replay.Alice.Zones.Graveyard.GetCards().Should().Contain(card => card.Name == Growth);
        Fingerprint(replay).Should().Be(resolvedFingerprint);

        await cancel.CancelAsync();
    }

    private static async Task Resolve(GameFacade facade, ChannelReader<PromptDto> prompts, PromptDto pending)
    {
        while (facade.LiveStack.Top is not null)
        {
            pending.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
            await facade.SubmitAsync(new PassPriorityCommand { PlayerId = pending.PlayerId });
            pending = await Read(prompts);
        }
    }

    private static Task<PromptDto> Read(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static bool Expects<T>(PromptDto prompt) where T : GameCommand => prompt.ExpectedKinds.Contains(typeof(T).Name);

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Hand: [Growth], Battlefield: ["Forest", Bearer]),
        new Seat(Battlefield: ["Grizzly Bears"])).Facade;

    private static Permanent FindBearer(Player player) =>
        (Permanent)player.Zones.Battlefield.GetCards().Single(card => card.Name == Bearer);

    private static CardDefinition PrintedDefinition(Permanent subject)
    {
        var definition = Assert.IsType<CardDefinition>(subject.PrintedBuild);
        definition.DefinitionKey.Should().Be(EmbeddedCardRepository.Shared.GetByName(Bearer)!.OracleId);
        definition.Faces[0].Abilities.Should().Equal(BenthicGiant.Definition.Faces[0].Abilities);
        return definition;
    }

    private static void AssertChoices(GameFacade facade)
    {
        using var scope = facade.Game.EnterScope();
        var subject = FindBearer(facade.Alice);
        var comparator = facade.Bob.Zones.Battlefield.GetCards().Single();
        Choices(facade.Driver!.ContextFor(facade.Alice)).Should().BeEquivalentTo([subject, comparator]);
        Choices(facade.Driver.ContextFor(facade.Bob)).Should().Equal(comparator);
    }

    private static IReadOnlyList<object> Choices(GameContext context) =>
        TargetEvaluator.Candidates(Target, context, new TargetChooser(context.Self, Source: null));

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
}
