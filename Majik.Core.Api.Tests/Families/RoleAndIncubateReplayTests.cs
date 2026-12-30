using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A game saved while a Role trigger asks for its target, with an Incubator on the battlefield.</summary>
public sealed class RoleAndIncubateReplayTests
{
    private const int Seed = 7473;
    private const string Beast = "Converter Beast";
    private const string Genealogist = "Redtooth Genealogist";

    private static GameFacade Position(int seats)
    {
        var caster = new Seat(Hand: [Beast, Genealogist], Battlefield: [.. Enumerable.Repeat("Forest", 7), "Grizzly Bears"]);
        return (seats == 2 ? LiveTable.Create(caster, new Seat())
            : LiveTable.Create(caster, new Seat(), new Seat(), new Seat())).Facade;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavedAtTheTargetChoice_EachCopyGoesOnWithItsOwnTarget(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var question = await Next(prompts);
        while (!question.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            question = await Answer(live, prompts, question, Cast(live, question));

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var fork = await GameFacade.FromSnapshot(save, () => Position(seats),
            g => g.SubscribePrompts(p => forkPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var again = await Next(forkPrompts);
        while (forkPrompts.Reader.TryRead(out var later)) again = later;
        Assert.Equal(["Converter Beast", "Grizzly Bears"], question.Candidates!.Select(c => c.Name).Order());
        Assert.Equal(question.Candidates!.Select(c => c.Name), again.Candidates!.Select(c => c.Name));

        await Finish(fork, forkPrompts, again, "Grizzly Bears", (3, 3));
        Assert.Empty(Roles(live));
        await Finish(live, prompts, question, Beast, (1, 2));
    }

    private static async Task Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto question, string host, (int, int) size)
    {
        question = await Answer(game, prompts, question,
            new ChooseTargetsCommand([question.Candidates!.Single(c => c.Name == host).InstanceId]));
        while (!game.LiveStack.IsEmpty || Roles(game).Count == 0)
            question = await Answer(game, prompts, question, SnapshotReplayTests.NextCommand(game, question));
        var role = Assert.Single(Roles(game));
        Assert.Equal(host, role.AttachedTo!.Name);
        Assert.Equal(size, (role.AttachedTo.GetEffectivePower(), role.AttachedTo.GetEffectiveToughness()));
        var incubator = Assert.Single(Permanents(game), p => p.Name == "Incubator Token");
        Assert.Equal(5, incubator.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.False(incubator.IsEffectivelyCreature());
    }

    private static GameCommand Cast(GameFacade game, PromptDto prompt)
    {
        var castable = prompt.LegalActions?.CastableCardIds ?? [];
        var next = game.Seats[0].Zones.Hand.CardsView.Where(c => c.Name is Beast or Genealogist)
            .OrderBy(c => c.Name, StringComparer.Ordinal).FirstOrDefault();
        return prompt.PlayerId == game.Seats[0].Id && next is not null && game.LiveStack.IsEmpty && castable.Contains(next.InstanceId)
            ? new CastSpellCommand(next.InstanceId, [], null, null)
            : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([.. Permanents(game).Where(p => p.Name == "Forest" && !p.IsTapped)
                    .Take(next?.Name == Genealogist ? 4 : 3).Select(p => p.InstanceId)])
                : SnapshotReplayTests.NextCommand(game, prompt);
    }

    private static List<Permanent> Permanents(GameFacade game) =>
        game.Seats[0].Zones.Battlefield.CardsView.OfType<Permanent>().ToList();

    private static List<Permanent> Roles(GameFacade game) => Permanents(game).Where(p => p.HasSubtype(CardSubtype.Role)).ToList();

    private static Task<PromptDto> Next(Channel<PromptDto> channel) =>
        channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(channel);
    }
}
