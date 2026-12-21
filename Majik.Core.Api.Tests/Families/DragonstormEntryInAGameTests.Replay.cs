using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DragonstormEntryInAGameTests
{
    [Fact]
    public async Task AReplayAtTheSecondEntrySearchPickMovesTheSameTwoLands()
    {
        const int seed = 348826372;
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: [Encroaching], Battlefield: ["Forest", "Forest", "Forest", "Forest"],
                Library: ["Plains", "Island", "Swamp", "Mountain"]), new Seat());
        static string Fingerprint(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack,
            game.Triggers.PendingCount, includeStackIdentity: true);

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, Encroaching);
        GameSnapshot? saved = null;
        PromptDto? savedOffer = null;
        string? before = null, resolved = null;
        var picks = 0;
        table.Observe = offer =>
        {
            if (saved is null && offer.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)) && ++picks == 2)
            {
                savedOffer = offer;
                before = Fingerprint(live);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && offer.ExpectedKinds.Contains(nameof(PassPriorityCommand))) resolved ??= Fingerprint(live);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        savedOffer.Should().NotBeNull();
        resolved.Should().NotBeNull().And.NotBe(before);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var offers = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(offer => offers.Writer.TryWrite(offer))).WaitAsync(HangGuard.Bound);
        Fingerprint(restored).Should().Be(before);

        var prompt = await offers.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (offers.Reader.TryRead(out var later)) prompt = later;
        prompt.ExpectedKinds.Should().Equal(savedOffer!.ExpectedKinds);
        prompt.Candidates!.Select(card => card.InstanceId).Should().Equal(savedOffer.Candidates!.Select(card => card.InstanceId));
        await restored.SubmitAsync(new ChooseLibraryPickCommand(prompt.Candidates![0].InstanceId) { PlayerId = prompt.PlayerId })
            .WaitAsync(HangGuard.Bound);
        while (!(await offers.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound)).ExpectedKinds.Contains(nameof(PassPriorityCommand))) { }
        Fingerprint(restored).Should().Be(resolved);
    }
}
