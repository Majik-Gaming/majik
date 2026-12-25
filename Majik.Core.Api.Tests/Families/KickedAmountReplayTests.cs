using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class KickedAmountReplayTests
{
    private const int Seed = 821;
    private const string Burst = "Burst Lightning";
    private const string Copy = ScenarioKit.SpellCopier;

    // CR 707.10, 707.10c: both occurrences keep their own targets and the kicked amount after a save.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ResumeWithTheSpellAndItsCopyOnTheStack(int seats, bool copy)
    {
        GameFacade Position()
        {
            var mine = new Seat(Hand: copy ? [Burst, Copy] : [Burst], Battlefield: [.. Enumerable.Repeat("Mountain", 7)]);
            var foe = new Seat(Battlefield: ["Wall of Stone", "Colossal Dreadmaw"]);
            return (seats == 2 ? LiveTable.Create(mine, foe) : LiveTable.Create(mine, foe, new Seat(), new Seat())).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.LegalActions is null || live.LiveStack.Top is not Spell { WasKicked: true } top || top.IsCopy != copy)
        {
            var burst = live.Alice.Zones.Hand.CardsView.FirstOrDefault(c => c.Name == Burst);
            var copier = live.Alice.Zones.Hand.CardsView.FirstOrDefault(c => c.Name == Copy);
            GameCommand command;
            if (prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastOptions?.FirstOrDefault(
                way => way.CardInstanceId == burst?.InstanceId && way.Kind == "Kicked") is { } kick)
                command = new CastSpellCommand(kick.CardInstanceId, [], null, null, kick.Id);
            else if (prompt.PlayerId == live.Alice.Id && copier is not null && live.LiveStack.Top is Spell { WasKicked: true }
                && prompt.LegalActions?.CastableCardIds.Contains(copier.InstanceId) == true)
                command = LiveTable.Cast(copier);
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                command = new ChooseTargetsCommand([prompt.StackCandidates?.FirstOrDefault()?.Id
                    ?? Target(live, live.LiveStack.IsEmpty ? "Wall of Stone" : "Colossal Dreadmaw").InstanceId]);
            else command = SnapshotReplayTests.NextCommand(live, prompt);
            await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Resolve(live, prompts, prompt, copy);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        prompt = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) prompt = later;
        Assert.Equal(expected, await Resolve(replay, repeated, prompt, copy));
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, bool copy)
    {
        Assert.Equal(copy ? 2 : 1, game.LiveStack.GetAll().Count);
        Assert.All(game.LiveStack.GetAll(), obj => Assert.True(Assert.IsType<Spell>(obj).WasKicked));
        while (!game.LiveStack.IsEmpty)
        {
            await game.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
        }
        Assert.Equal(4, Target(game, "Wall of Stone").MarkedDamage);
        Assert.Equal(copy ? 4 : 0, Target(game, "Colossal Dreadmaw").MarkedDamage);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static Permanent Target(GameFacade game, string name) =>
        (Permanent)game.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == name);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
