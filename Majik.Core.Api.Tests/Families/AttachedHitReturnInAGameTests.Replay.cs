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

public sealed partial class AttachedHitReturnInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SavingAtTheReturnQuestionRestoresTheChoice(int seats, bool leavesDuringChoice)
    {
        const int seed = 623;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position(seats);
        using var live = table.Facade;
        var liveSword = table.In(table.Alice, ZoneType.Battlefield, Sword);
        var liveHost = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var liveTarget = table.In(table.Alice, ZoneType.Graveyard, "Hill Giant");
        liveHost.ClearSummoningSickness();
        table.KeepOpeningHands = true;
        table.Seed = seed;
        table.Attack.Add(liveHost.InstanceId);
        table.PreferTargets.AddRange([liveHost.InstanceId, liveTarget.InstanceId]);
        GameSnapshot? saved = null;
        YesNoViewDto? asked = null;
        string? expected = null;
        table.Observe = prompt =>
        {
            if (prompt.YesNoView is { } question && question.SourceCardName == Sword)
            {
                Assert.Null(saved);
                Assert.Equal(23, table.Alice.LifeTotal);
                Assert.Equal(ZoneType.Graveyard, liveTarget.Zone);
                asked = question;
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
            }
            if (saved is not null && liveTarget.Zone == ZoneType.Hand)
                expected ??= Fingerprint(live);
        };
        var equipped = false;
        await table.RunAsync(prompt =>
        {
            if (equipped || prompt.LegalActions?.ActivatableAbilities.FirstOrDefault(offer =>
                    offer.PermanentInstanceId == liveSword.InstanceId) is not { } offer) return null;
            equipped = true;
            return new ActivateAbilityCommand(liveSword.InstanceId, offer.AbilityId);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(expected);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(seats).Facade,
            game => game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(asked, restored.YesNoView);
        Assert.Equal(23, replay.Alice.LifeTotal);

        if (leavesDuringChoice)
        {
            await replay.ConcedeAsync(restored.PlayerId).WaitAsync(HangGuard.Bound);
            Assert.True(replay.Alice.HasLost);
            Assert.DoesNotContain(replay.Alice.Zones.Hand.GetCards(), card => card.InstanceId == liveTarget.InstanceId);
            Assert.Equal(3, replay.Seats.Count(seat => !seat.HasLost));
            return;
        }

        await replay.SubmitAsync(new ChooseYesNoCommand(true) { PlayerId = restored.PlayerId }).WaitAsync(HangGuard.Bound);
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        Assert.Contains(replay.Alice.Zones.Hand.GetCards(), card => card.InstanceId == liveTarget.InstanceId);
        Assert.Equal(expected, Fingerprint(replay));
    }

    private static LiveTable Position(int seats)
    {
        var you = new Seat(Battlefield: ["Grizzly Bears", Sword, "Wastes", "Wastes"], Graveyard: ["Hill Giant", "Forest"]);
        var table = seats == 2 ? LiveTable.Create(you, new Seat()) : LiveTable.Create(you, new Seat(), new Seat(), new Seat());
        ((Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears")).ClearSummoningSickness();
        return table;
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
