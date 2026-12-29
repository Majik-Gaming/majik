using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class CreatureAuraSurveilReplayTests
{
    private const int Seed = 4803;

    [Fact]
    public async Task AReplayResumesTheSurveilAfterBothTheHostAndAuraDie()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var original = table.Facade;
        var aura = table.In(table.Alice, ZoneType.Hand, "Failed Conversion");
        var host = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(host.InstanceId);
        table.SurveilToGraveyard = true;
        GameSnapshot? snapshot = null;
        Guid[]? choices = null;
        string? expected = null;
        table.Observe = prompt =>
        {
            if (prompt.SurveilView is not null)
            {
                Assert.Equal(ZoneType.Graveyard, aura.Zone);
                Assert.Equal(ZoneType.Graveyard, host.Zone);
                Assert.Equal(table.Alice.Id, prompt.PlayerId);
                choices = [.. prompt.SurveilView.Select(card => card.InstanceId)];
                snapshot = original.SaveSnapshot();
            }
            else if (snapshot is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                expected ??= Fingerprint(original);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(aura)));
        Assert.Empty(table.Problems);
        Assert.NotNull(snapshot);
        Assert.NotNull(choices);
        Assert.Equal(2, choices.Length);
        Assert.NotNull(expected);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var question = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) question = later;
        Assert.Equal(replay.Alice.Id, question.PlayerId);
        Assert.Equal(choices, question.SurveilView!.Select(card => card.InstanceId));

        await replay.SubmitAsync(new ChooseSurveilCommand(choices, []) { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
        var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
        Assert.Equal(expected, Fingerprint(replay));
    }

    private static LiveTable Position()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Failed Conversion"], Battlefield: ["Swamp", "Swamp", "Swamp", "Swamp", "Swamp"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat(), new Seat());
        table.Seed = Seed;
        table.KeepOpeningHands = true;
        return table;
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
}
