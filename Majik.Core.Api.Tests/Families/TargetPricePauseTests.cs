using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A cast whose price depends on its targets, stopped at its target question or at its payment (CR 601.2c, 601.2g): a
/// save resumes to the same game, backing out restores everything, and a player can leave there.</summary>
public sealed class TargetPricePauseTests
{
    private const int Seed = 7536;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASaveInsideTheCastResumesToTheSameGame(bool atPayment)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var live = table.Facade;
        GameSnapshot? saved = null;
        PromptDto? savedPrompt = null;
        string? atSave = null, after = null;
        table.TargetAnswer = Two;
        table.Observe = prompt =>
        {
            if (saved is null && Stops(prompt, atPayment))
            {
                (savedPrompt, atSave) = (prompt, Print(live));
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) after ??= Print(live);
        };
        await table.RunAsync(table.InMain(() => Cast(table)));
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(after);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        Assert.Equal(atSave, Print(replay));
        var question = await Next();
        Assert.Equal(savedPrompt!.Label, question.Label);
        Assert.Equal(savedPrompt.TargetsView?.MaxTargets, question.TargetsView?.MaxTargets);
        Assert.Equal(savedPrompt.Candidates?.Select(card => card.InstanceId), question.Candidates?.Select(card => card.InstanceId));
        while (!question.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
        {
            await replay.SubmitAsync(((GameCommand?)Two(question) ?? new ChooseManaCommand([])) with { PlayerId = question.PlayerId })
                .WaitAsync(HangGuard.Bound);
            question = await Next();
        }
        Assert.Equal(after, Print(replay));

        async Task<PromptDto> Next()
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var later)) prompt = later;
            return prompt;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackingOutLeavesNoTargetsAndTheNextCastPaysForItsOwn(bool atPayment)
    {
        var table = Position();
        using var live = table.Facade;
        var spell = (Card)table.In(table.Alice, ZoneType.Hand, "Blinding Flare");
        var backedOut = false;
        var prices = new List<int>();
        table.TargetAnswer = prompt => backedOut
            ? new ChooseTargetsCommand([table.In(table.Bob, ZoneType.Battlefield, "Hill Giant").InstanceId]) : Two(prompt);
        table.CancelAt = prompt => !backedOut && Stops(prompt, atPayment) && (backedOut = true);
        table.Observe = _ => prices.Add(table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(land => land.IsTapped));
        await table.RunAsync(table.InMain(() => Cast(table), () =>
        {
            Assert.Null(spell.PendingCastTargets);
            Assert.Equal(ZoneType.Hand, spell.Zone);
            Assert.Equal(0, prices[^1]);
            return Cast(table);
        }));
        Assert.Empty(table.Problems);
        Assert.True(backedOut);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(1, prices.Max());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlayerCanLeaveInsideTheCast(bool atPayment)
    {
        var table = Position(taxed: true);
        using var live = table.Facade;
        Task? concession = null;
        PromptDto? asked = null;
        // The question open as the player leaves is asked again without what left with them (CR 800.4a).
        table.CancelPrompt = prompt => ReferenceEquals(asked, prompt);
        table.TargetAnswer = Two;
        table.Observe = prompt =>
        {
            if (concession is not null || !Stops(prompt, atPayment)) return;
            asked = prompt;
            concession = live.ConcedeAsync(table.Carol.Id);
        };
        await table.RunAsync(table.InMain(() => Cast(table)));
        Assert.Empty(table.Problems);
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.True(table.Carol.HasLost);
        Assert.Equal(ZoneType.Graveyard, table.Alice.Zones.Graveyard.GetCards().Single(card => card.Name == "Blinding Flare").Zone);
    }

    private static LiveTable Position(bool taxed = false)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Blinding Flare"], Battlefield: ["Mountain", "Mountain", "Mountain"]),
            new Seat(Battlefield: ["Hill Giant", "Grizzly Bears", "Air Elemental"]),
            new Seat(Battlefield: [taxed ? "Boreal Elemental" : "Craw Wurm"]), new Seat());
        table.Seed = Seed;
        table.KeepOpeningHands = true;
        return table;
    }

    private static CastSpellCommand Cast(LiveTable table) =>
        LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Blinding Flare"));

    private static bool Stops(PromptDto prompt, bool atPayment) => prompt.ExpectedKinds.Contains(
        atPayment ? nameof(ChooseManaCommand) : nameof(ChooseTargetsCommand));

    private static ChooseTargetsCommand? Two(PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
        ? new([.. prompt.Candidates!.Where(card => card.Name is "Hill Giant" or "Grizzly Bears").Select(card => card.InstanceId)]) : null;

    private static string Print(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
}
