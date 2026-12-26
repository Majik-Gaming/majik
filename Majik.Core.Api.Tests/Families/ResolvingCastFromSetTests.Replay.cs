using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ResolvingCastFromSetTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EitherPromptSavesAndReplaysThroughAnIndependentNestedFork(bool exile)
    {
        var commands = Channel.CreateUnbounded<PromptDto>();
        using var live = ReplayPosition(exile);
        using var watching = live.SubscribePrompts(prompt => commands.Writer.TryWrite(prompt));
        var original = await ReachOffer(live, commands, exile);
        var found = OfferedCard(live, original, exile);

        var firstFork = Channel.CreateUnbounded<PromptDto>();
        using var restored = await Restore(live, firstFork, exile);
        var restoredOffer = await CurrentPrompt(firstFork);
        Assert.Equal(found.Ref, OfferedCard(restored, restoredOffer, exile).Ref);

        var secondFork = Channel.CreateUnbounded<PromptDto>();
        using var nested = await Restore(restored, secondFork, exile);
        var nestedOffer = await CurrentPrompt(secondFork);
        Assert.Equal(found.Ref, OfferedCard(nested, nestedOffer, exile).Ref);

        var fingerprint = await AnswerOffer(nested, secondFork, nestedOffer, exile, accept: true);
        await AnswerOffer(restored, firstFork, restoredOffer, exile, accept: false);
        Assert.Equal(exile ? ZoneType.Exile : ZoneType.Library, found.Zone);
        Assert.Equal(fingerprint, await AnswerOffer(live, commands, original, exile, accept: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDepartingCasterCannotCompleteEitherOffer(bool exile)
    {
        using var game = ReplayPosition(exile);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var offer = await ReachOffer(game, prompts, exile);
        var card = OfferedCard(game, offer, exile);

        await game.ConcedeAsync(game.Alice.Id).WaitAsync(HangGuard.Bound);
        var next = await CurrentPrompt(prompts);

        Assert.True(game.Alice.HasLost);
        Assert.NotEqual(game.Alice.Id, next.PlayerId);
        Assert.True(game.LiveStack.IsEmpty);
        Assert.True(card.HasLeftTheGame);
    }

    private static GameFacade ReplayPosition(bool exile)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(23744));
        var repository = EmbeddedCardRepository.Shared;
        EffectDef effect = exile ? new EffectDef.ExileUntilNonlandCastOrHand(8)
            : new LookAndOffer(EffectCast.WithoutPayingUpTo(5), Count: 2);
        var definition = CardDefinition.Creature("Ornithopter", "{0}", 0, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf("this creature"), effect)).Build();
        var library = Enumerable.Repeat("Hill Giant", 16).ToArray();
        ICard Shell(string name) => DeckCardShellBuilder.Build(repository.GetByName(name)!);

        var game = GameFacade.Create(new GameSetup(
            Enumerable.Range(0, 4).Select(seat => new SeatSetup($"Seat {seat + 1}",
                (seat == 0 ? library.Append(definition.Name) : library).Select(Shell).ToList())).ToList(), repository,
            new GameOptions { DefinitionOverrides = new Dictionary<string, CardDefinition> { [definition.Name] = definition } }));
        game.Place(game.Alice, game.Alice.Zones.Library.CardsView.Single(card => card.Name == definition.Name), ZoneType.Hand);
        return game;
    }

    private static async Task<PromptDto> ReachOffer(GameFacade game, Channel<PromptDto> prompts, bool exile)
    {
        var source = game.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Ornithopter");
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(23744));
        var prompt = await CurrentPrompt(prompts);
        for (var i = 0; i < 64; i++)
        {
            if (exile ? prompt.YesNoView?.Question == "Cast Hill Giant without paying its mana cost?"
                : prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)))
            {
                Assert.Equal(game.Alice.Id, prompt.PlayerId);
                return prompt;
            }
            var play = game.CurrentPhase == StepStateType.PreCombatMain && prompt.PlayerId == game.Alice.Id
                && source.Zone == ZoneType.Hand && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand));
            var command = play ? LiveTable.Cast(source) : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Send(game, prompts, prompt, command);
        }
        throw new InvalidOperationException("No resolving cast offer arrived.");
    }

    private static Card OfferedCard(GameFacade game, PromptDto offer, bool exile)
    {
        if (exile) return Assert.IsAssignableFrom<Card>(Assert.Single(game.Alice.Zones.Exile.CardsView));
        Assert.Equal(2, offer.LibraryView?.Count);
        var card = Assert.IsAssignableFrom<Card>(game.Alice.Zones.Library.CardsView[0]);
        Assert.Contains(offer.Candidates!, candidate => candidate.InstanceId == card.InstanceId);
        Assert.All(game.Seats.Skip(1), viewer => Assert.False(SeatCardView.Of(viewer, card).MayKnowFace));
        return card;
    }

    private static async Task<string> AnswerOffer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer,
        bool exile, bool accept)
    {
        var card = OfferedCard(game, offer, exile);
        GameCommand answer = exile ? new ChooseYesNoCommand(accept) : new ChooseLibraryPickCommand(accept ? card.InstanceId : null);
        var next = await Send(game, prompts, offer, answer);
        Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
        Assert.Null(game.LiveStack.CurrentlyResolving);
        Assert.Equal(accept ? ZoneType.Stack : exile ? ZoneType.Hand : ZoneType.Library, card.Zone);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static Task<GameFacade> Restore(GameFacade source, Channel<PromptDto> prompts, bool exile)
    {
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(source.SaveSnapshot()))!;
        return GameFacade.FromSnapshot(save, () => ReplayPosition(exile),
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
    }

    private static async Task<PromptDto> Send(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await CurrentPrompt(prompts);
    }

    private static async Task<PromptDto> CurrentPrompt(Channel<PromptDto> prompts)
    {
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        return current;
    }
}
