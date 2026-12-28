using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EachPlayerExileInAGameTests
{
    [Fact]
    public async Task ADepartedChoosersAnswerIsRemovedFromTheOfferAndTheBatch()
    {
        const int seed = 112;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var first = await FirstChoice(live, prompts);
        Assert.Equal(live.Bob.Id, first.PlayerId);
        await Answer(live, first, Choose(first, "Forest"));
        var second = await Next(prompts);
        Assert.Equal(live.Seats[2].Id, second.PlayerId);
        Assert.Contains("Bob chose Forest", second.Label);
        Assert.Empty(live.Bob.Zones.Exile.CardsView);

        var departure = live.ConcedeAsync(live.Bob.Id);
        var refreshed = await Next(prompts);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.Equal(second.PlayerId, refreshed.PlayerId);
        Assert.DoesNotContain("Forest", refreshed.Label);
        await Finish(live, prompts, refreshed, "Island");

        Assert.True(live.Bob.HasLost);
        Assert.Empty(live.Bob.Zones.Exile.CardsView);
        Assert.Equal("Island", Assert.Single(live.Seats[2].Zones.Exile.CardsView).Name);
        Assert.Equal("Mountain", Assert.Single(live.Seats[3].Zones.Exile.CardsView).Name);
    }

    [Fact]
    public async Task TheChooserWhoLeavesGivesNothingAndTheOthersStillChoose()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(112));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var bob = await FirstChoice(live, prompts);
        await Answer(live, bob, Choose(bob, "Forest"));
        var carol = await Next(prompts);
        Assert.Equal(live.Seats[2].Id, carol.PlayerId);
        await live.ConcedeAsync(carol.PlayerId).WaitAsync(HangGuard.Bound);
        var dave = await Next(prompts);
        Assert.Equal(live.Seats[3].Id, dave.PlayerId);
        Assert.Contains("Bob chose Forest", dave.Label);
        await Finish(live, prompts, dave, "Island");
        Assert.Empty(live.Seats[2].Zones.Exile.CardsView);
        Assert.Equal(new[] { "Forest", "Mountain", "Grizzly Bears" },
            live.Game.ExiledWith(Source(live).Ref).Select(card => card.Name));
    }

    [Fact]
    public async Task SavingMidChoicePreservesEarlierAnswersAndAllowsAnIndependentBranch()
    {
        const int seed = 112;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var liveMoves = Watch(live);
        var bob = await FirstChoice(live, prompts);
        await Answer(live, bob, Choose(bob, "Forest"));
        var carol = await Next(prompts);
        Assert.Equal(live.Seats[2].Id, carol.PlayerId);
        Assert.Contains("Bob chose Forest", carol.Label);
        Assert.Empty(live.Bob.Zones.Exile.CardsView);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var before = Fingerprint(live);
        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using (var fork = await Restore(snapshot, forkPrompts))
        {
            var forkChoice = await OpenChoice(forkPrompts);
            Assert.Equal(carol.PlayerId, forkChoice.PlayerId);
            Assert.Equal(carol.Label, forkChoice.Label);
            Assert.Equal(carol.ChoiceOptions, forkChoice.ChoiceOptions);
            await Finish(fork, forkPrompts, forkChoice, "Hill Giant");
            Assert.Equal("Hill Giant", Assert.Single(fork.Seats[2].Zones.Exile.CardsView).Name);
        }

        Assert.Equal(before, Fingerprint(live));
        Assert.Empty(liveMoves);
        await Finish(live, prompts, carol, "Island");

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Restore(snapshot, replayPrompts);
        var replayMoves = Watch(replay);
        var replayChoice = await OpenChoice(replayPrompts);
        Assert.Equal(carol.Label, replayChoice.Label);
        Assert.Equal(carol.ChoiceOptions, replayChoice.ChoiceOptions);
        await Finish(replay, replayPrompts, replayChoice, "Island");

        Assert.Equal(Fingerprint(live), Fingerprint(replay));
        Assert.Equal(liveMoves, replayMoves);
        Assert.Equal(new[] { "Forest", "Island", "Mountain", "Grizzly Bears" }, liveMoves.Select(move => move.Name));
        Assert.Equal(live.Game.ExiledWith(Source(live).Ref).Select(card => ((Card)card).Ref),
            replay.Game.ExiledWith(Source(replay).Ref).Select(card => ((Card)card).Ref));
    }

    [Fact]
    public async Task AChoiceFromAHiddenHandIsNotDisclosedToTheNextChooser()
    {
        using var live = LiveTable.Create(new Seat(), new Seat(Hand: ["Forest"]),
            new Seat(Hand: ["Island"])).Facade;
        var frame = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default,
            new EffectDef.EachPlayerExiles(ZoneCardChoosers.EachOpponent, ZoneType.Hand), TimingDef.AnyTime);
        StartingPosition.Put(live, live.Alice, BuildFixture(live.Alice, frame), ZoneType.Battlefield);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var first = await FirstChoice(live, prompts);
        Assert.Equal(live.Bob.Id, first.PlayerId);
        await Answer(live, first, Choose(first, "Forest"));
        var second = await Next(prompts);
        Assert.Equal(live.Seats[2].Id, second.PlayerId);
        Assert.DoesNotContain("Forest", second.Label);
        Assert.DoesNotContain(second.ChoiceOptions!, option => option.Label == "Forest");
        Assert.Empty(live.Bob.Zones.Exile.CardsView);
        await Answer(live, second, Choose(second, "Island"));
        await Next(prompts);
        Assert.Equal("Forest", Assert.Single(live.Bob.Zones.Exile.CardsView).Name);
        Assert.Equal("Island", Assert.Single(live.Seats[2].Zones.Exile.CardsView).Name);
    }

    private static GameFacade Position()
    {
        var facade = LiveTable.Create(new Seat(Graveyard: ["Grizzly Bears"]), new Seat(Graveyard: ["Forest"]),
            new Seat(Graveyard: ["Island", "Hill Giant"]), new Seat(Graveyard: ["Mountain"])).Facade;
        StartingPosition.Put(facade, facade.Alice, NamedCardFactory.Create(CardName, facade.Alice), ZoneType.Battlefield);
        return facade;
    }

    private static Permanent Source(GameFacade facade) =>
        Assert.IsAssignableFrom<Permanent>(Assert.Single(facade.Alice.Zones.Battlefield.CardsView));

    private static List<(string Name, ObjectRef Object)> Watch(GameFacade facade)
    {
        var moves = new List<(string Name, ObjectRef Object)>();
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Exile && move.Card is Card card) moves.Add((card.Name, card.Ref));
        });
        return moves;
    }

    private static async Task<PromptDto> FirstChoice(GameFacade game, Channel<PromptDto> prompts)
    {
        var source = Source(game);
        var activated = false;
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(112));
        for (var count = 0; count < 40; count++)
        {
            var prompt = await Next(prompts);
            if (IsExileChoice(prompt)) return prompt;
            if (!activated && prompt.LegalActions?.ActivatableAbilities.Any(action => action.PermanentInstanceId == source.InstanceId) == true)
            {
                activated = true;
                await Answer(game, prompt, new ActivateAbilityCommand(source.InstanceId, Activation(source).Id));
            }
            else await Answer(game, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        }
        throw new InvalidOperationException("The activation did not reach its first exile choice.");
    }

    private static async Task Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, string carolChoice)
    {
        for (var count = 0; count < 3 && IsExileChoice(prompt); count++)
        {
            var player = game.Seats.Single(player => player.Id == prompt.PlayerId);
            var name = player == game.Alice ? "Grizzly Bears" : player == game.Seats[2] ? carolChoice : "Mountain";
            Assert.Equal(player == game.Alice ? 0 : 1, prompt.ChoiceView!.Min);
            await Answer(game, prompt, Choose(prompt, name));
            prompt = await Next(prompts);
        }
        Assert.False(IsExileChoice(prompt));
        Assert.True(game.LiveStack.IsEmpty);
    }

    private static async Task<GameFacade> Restore(GameSnapshot snapshot, Channel<PromptDto> prompts)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(112));
        return await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
    }

    private static async Task<PromptDto> OpenChoice(Channel<PromptDto> prompts)
    {
        var prompt = await Next(prompts);
        while (prompts.Reader.TryRead(out var newer)) prompt = newer;
        Assert.True(IsExileChoice(prompt));
        return prompt;
    }

    private static bool IsExileChoice(PromptDto prompt) =>
        prompt.ChoiceView is not null && prompt.Label?.StartsWith("Choose a card from your ", StringComparison.Ordinal) == true;

    private static ChoiceCommand Choose(PromptDto prompt, string label) => new(prompt.ChoiceView!.Kind,
        [Assert.Single(prompt.ChoiceOptions!, option => option.Label == label).Id]);

    private static Task Answer(GameFacade game, PromptDto prompt, GameCommand answer) =>
        game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
}
