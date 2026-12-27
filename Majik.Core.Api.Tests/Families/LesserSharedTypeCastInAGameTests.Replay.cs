using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.IndependentReprove;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LesserSharedTypeCastInAGameTests
{
    private const int Seed = 348796398;
    private const string HeldSpell = "Lightning Bolt";
    private const string FirstSpell = "Beast Within";

    [Fact]
    public async Task ThePrivateOfferReplaysAndForksIndependentlyAndEndsIfTheCasterLeaves()
    {
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var cast = Assert.Single(live.Alice.Zones.Hand.CardsView, card => card.Name == FirstSpell);
        var offered = Assert.Single(live.Alice.Zones.Hand.CardsView, card => card.Name == HeldSpell);

        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var choice = await Next(prompts);
        for (var i = 0; !Offers(choice, offered) && i < 64; i++)
        {
            var command = choice.PlayerId == live.Alice.Id && cast.Zone == ZoneType.Hand
                && live.CurrentPhase == StepStateType.PreCombatMain
                && choice.LegalActions?.CastableCardIds.Contains(cast.InstanceId) == true
                    ? LiveTable.Cast(cast)
                    : AnswerOtherPrompt(live, choice);
            choice = await Send(live, prompts, choice, command);
        }

        Assert.True(Offers(choice, offered));
        Assert.Equal(live.Alice.Id, choice.PlayerId);
        Assert.All(live.Seats.Skip(1), viewer =>
        {
            Assert.False(SeatCardView.Of(viewer, offered).MayKnowFace);
            var state = JsonSerializer.Serialize(live.GetStateFor(viewer.Id));
            Assert.DoesNotContain(HeldSpell, state);
            Assert.DoesNotContain(offered.InstanceId.ToString(), state, StringComparison.OrdinalIgnoreCase);
        });

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var accepted = await Restore(saved);
        using var declined = await Restore(saved);
        using var departed = await Restore(saved);
        Assert.Equal(choice.Candidates!.Select(card => card.InstanceId),
            accepted.Offer.Candidates!.Select(card => card.InstanceId));
        Assert.Equal(Fingerprint(live), Fingerprint(accepted.Game));
        Assert.Equal(Fingerprint(live), Fingerprint(declined.Game));

        var decline = new ChoiceCommand("PickOne", []);
        await Send(declined.Game, declined.Prompts, declined.Offer, decline);
        Assert.Single(declined.Game.Alice.Zones.Battlefield.CardsView, card => card.Name == Token);
        Assert.Equal(ZoneType.Hand, offered.Zone);

        await departed.Game.ConcedeAsync(departed.Game.Alice.Id).WaitAsync(HangGuard.Bound);
        Assert.NotEqual(departed.Game.Alice.Id, (await Next(departed.Prompts)).PlayerId);
        Assert.True(departed.Game.Alice.HasLost);
        Assert.DoesNotContain(departed.Game.Seats.SelectMany(player => player.Zones.Battlefield.CardsView), card => card.Name == Token);

        Assert.Equal(await Accept(live, prompts, choice), await Accept(accepted.Game, accepted.Prompts, accepted.Offer));
    }

    private static bool Offers(PromptDto prompt, ICard card) =>
        prompt is { ChoiceView.Kind: "PickOne" } && prompt.Candidates?.Any(item => item.InstanceId == card.InstanceId) == true;

    private static async Task<string> Accept(GameFacade game, Channel<PromptDto> prompts, PromptDto choice)
    {
        var casts = new List<string>();
        game.EventBus.Subscribe<SpellCastEvent>(cast => casts.Add(cast.Spell.Card.Name));
        var target = await Send(game, prompts, choice,
            new ChoiceCommand("PickOne", [Assert.Single(choice.Candidates!).InstanceId]));
        var next = await Send(game, prompts, target, AnswerOtherPrompt(game, target));
        if (next.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
            await Send(game, prompts, next, new ChooseManaCommand([]));
        Assert.Equal([HeldSpell], casts);
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.CardsView, card => card.Name == Token);
        return Fingerprint(game);
    }

    private static GameFacade Position()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        const string commander = "Isamaru, Hound of Konda";
        return WireTable.Commander(
            new WireSeat(commander, Hand: [HeldSpell, FirstSpell], Battlefield: [Baral, "Forest", "Mountain", "Mountain"]),
            new WireSeat(commander, Battlefield: ["Grizzly Bears"]),
            new WireSeat(commander), new WireSeat(commander)).Facade;
    }

    private static GameCommand AnswerOtherPrompt(GameFacade game, PromptDto prompt)
    {
        if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            return new ChooseTargetsCommand([prompt.PlayerCandidates?.FirstOrDefault(player => player.Id == game.Bob.Id)?.Id
                ?? prompt.Candidates!.First(card => card.Name == "Grizzly Bears").InstanceId]);
        return prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
            : SnapshotReplayTests.NextCommand(game, prompt);
    }

    private static async Task<RestoredOffer> Restore(GameSnapshot snapshot)
    {
        var prompts = Channel.CreateUnbounded<PromptDto>();
        var game = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        return new(game, prompts, await Next(prompts));
    }

    private static async Task<PromptDto> Send(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts)
    {
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        return current;
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private sealed record RestoredOffer(GameFacade Game, Channel<PromptDto> Prompts, PromptDto Offer) : IDisposable
    {
        public void Dispose() => Game.Dispose();
    }
}
