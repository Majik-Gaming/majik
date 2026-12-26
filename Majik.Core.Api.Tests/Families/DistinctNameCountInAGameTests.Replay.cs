using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DistinctNameCountInAGameTests
{
    [Theory]
    [InlineData("Awakened Amalgam", 2)]
    [InlineData("Awakened Amalgam", 4)]
    [InlineData("The Traveler", 2)]
    [InlineData("The Traveler", 4)]
    public async Task AForkAndItsForkReadTheirOwnNames(string name, int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Island");
        var forest = game.Place(game.Alice, "Forest");
        var watcher = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "GGUU");
        Assert.True(await game.CastAsync(game.Alice, watcher));
        Assert.Equal(2, watcher.GetEffectivePower());

        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        fork.Game.Services.Zones.MoveCard(fork.State.CardMap[forest.InstanceId], ZoneType.Battlefield, ZoneType.Exile);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();

        Assert.Equal(1, ((Creature)fork.State.CardMap[watcher.InstanceId]).GetEffectivePower());
        Assert.Equal(2, ((Creature)nested.State.CardMap[watcher.InstanceId]).GetEffectivePower());
        await game.ResolveAsync();
        Assert.Equal(2, watcher.GetEffectivePower());

        static SandboxGame Fork(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(45),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
            EmbeddedCardRepository.Shared);
    }

    [Theory]
    [InlineData("Awakened Amalgam", 2)]
    [InlineData("Awakened Amalgam", 4)]
    [InlineData("The Traveler", 2)]
    [InlineData("The Traveler", 4)]
    public async Task ASavedCastReplaysToTheSameSize(string name, int seats)
    {
        var table = Position();
        using var live = table.Facade;
        var watcher = table.In(table.Alice, ZoneType.Hand, name);
        GameSnapshot? announced = null;
        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || !table.IsMain || prompt.LegalActions is null) return null;
            if (watcher.Zone == ZoneType.Stack) announced ??= live.SaveSnapshot();
            return watcher.Zone == ZoneType.Hand ? LiveTable.Cast(watcher) : null;
        });
        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Battlefield, watcher.Zone);
        Assert.Equal(2, ((Creature)watcher).GetEffectivePower());

        var prompts = Channel.CreateUnbounded<PromptDto>();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(announced)))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            host => host.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var prompt = await Next();
        while (prompts.Reader.TryRead(out var later)) prompt = later;
        while (!replay.LiveStack.IsEmpty)
        {
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next();
        }

        var again = Assert.Single(replay.Alice.Zones.Battlefield.CardsView.OfType<Creature>(), c => c.Name == name);
        Assert.Equal(2, again.GetEffectivePower());
        Assert.Equal(((Creature)watcher).GetEffectiveToughness(), again.GetEffectiveToughness());

        Task<PromptDto> Next() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        LiveTable Position()
        {
            var alice = new Seat(Hand: [name], Battlefield: ["Island", "Island", "Forest", "Forest"]);
            var table = seats == 2 ? LiveTable.Create(alice, new()) : LiveTable.Create(alice, new(), new(), new());
            table.KeepOpeningHands = true;
            return table;
        }
    }
}
