using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// Agatha's Soul Cauldron is refused while line 2 does not work whole (a granted mana ability with a cost
/// beyond {T} is missing, <see cref="CauldronOpenPartsInAGameTests"/>): in a player's game, at the deck
/// check and in a game restored from a save, each with the reason.
/// </summary>
public sealed class CauldronRefusedInAGameTests
{
    private const string Cauldron = "Agatha's Soul Cauldron";
    private const string Reason = "Agatha's Soul Cauldron is not proved in a game yet: line 2 not proved.";

    [Fact]
    public async Task APlayersGameRefusesTheCast_AndShowsWhy()
    {
        using var game = new TestGame(playersGame: true);
        game.SetTurn(game.Alice);
        var cauldron = game.Place(game.Alice, Cauldron, ZoneType.Hand);
        game.AddMana(game.Alice, "2");

        (await game.CastAsync(game.Alice, cauldron)).Should().BeFalse("a player's game refuses it");

        cauldron.Zone.Should().Be(ZoneType.Hand);
        CardPlayability.Of(cauldron).Should().Be(new CardPlayability.Verdict(false, Reason, CardRecords.NotProvedSummary));
        var seen = StateSnapshotter.Snapshot(Guid.NewGuid(), 1, Majik.Core.StateMachine.StepStateType.PreCombatMain, game.Alice,
                game.Game.Players, game.Services.Stack, viewer: game.Alice)
            .Players.Single(p => p.Id == game.Alice.Id).Hand.Cards.Single(c => c.InstanceId == cauldron.InstanceId);
        seen.IsPlayable.Should().BeFalse();
        seen.NotPlayableReason.Should().Be(Reason);
    }

    [Fact]
    public void ADeckThatHoldsIt_IsRefusedByTheDeckCheck_WithTheReason()
    {
        DeckCheck.Problems([new(Cauldron, 4), new("Forest", 56)], [], GameFormat.Modern, EmbeddedCardRepository.Shared)
            .Should().ContainSingle().Which.Should().Match<DeckProblem>(p =>
                p.Kind == DeckProblemKind.NotPlayable && p.CardName == Cauldron && p.Message == $"not playable: {Reason}");
    }

    [Fact]
    public async Task ASaveOfAGameThatHoldsIt_Loads_AndItIsStillRefused()
    {
        const int seed = 41;
        static GameFacade Build()
        {
            static ICard[] Deck() => Enumerable.Range(0, 20)
                .Select(_ => DeckCardShellBuilder.Build(EmbeddedCardRepository.Shared.GetByName(Cauldron)!))
                .ToArray();
            return GameFacade.Create(new GameSetup([new("Alice", Deck()), new("Bob", Deck())],
                EmbeddedCardRepository.Shared, new GameOptions { UnprovedCardsArePlayable = false }));
        }

        using var stop = new CancellationTokenSource();
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Build();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            while (prompt.LegalActions is null)
            {
                await live.SubmitAsync(new MulliganCommand(Keep: true) { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }
            NotOffered(prompt, live);
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Build,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var restored = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            NotOffered(restored, replay);

            // A save of another build, one from before the refusal included, says why it does not load.
            var other = async () => await GameFacade.FromSnapshot(saved with { EngineBuildId = "another" }, Build);
            (await other.Should().ThrowAsync<InvalidOperationException>()).WithMessage(GameSnapshot.DifferentVersionMessage);
        }
        finally
        {
            await stop.CancelAsync();
        }

        static void NotOffered(PromptDto prompt, GameFacade facade)
        {
            facade.Seats[0].Zones.Hand.GetCards().Should().NotBeEmpty().And.OnlyContain(c => c.Name == Cauldron);
            prompt.LegalActions!.CastableCardIds.Should().BeEmpty("the card is refused");
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }
}
