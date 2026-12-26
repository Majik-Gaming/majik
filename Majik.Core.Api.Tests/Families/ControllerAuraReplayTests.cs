using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.ControllerCreatureAuraInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class ControllerAuraReplayTests
{
    private const int Seed = 199;
    private const string SecondHost = "Runeclaw Bear";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ARecordedAttachmentMoveUsesTheSameLegalHostAfterRebuild(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position(seats);
        using var live = table.Facade;
        var aura = table.In(live.Alice, ZoneType.Hand, Knowledge);
        var first = Find(live, Bear);
        table.PreferTargets.Add(first.InstanceId);
        var attempted = 0;
        var saves = new List<(GameSnapshot Snapshot, string Fingerprint, string Host)>();
        await table.RunAsync(table.InMain(
            () => LiveTable.Cast(aura),
            () => Move("Refuse opposing host", Bear),
            () => Move("Attach to second host", Bear),
            () => { Save(SecondHost); return new PassPriorityCommand(); }), maxTurns: 1);
        Assert.Empty(table.Problems);
        Assert.Equal(2, attempted);
        Assert.Equal(3, saves.Count);

        foreach (var (snapshot, fingerprint, host) in saves)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            using var replay = await GameFacade.FromSnapshot(snapshot, () => Position(seats).Facade).WaitAsync(HangGuard.Bound);
            Assert.Equal(fingerprint, Fingerprint(replay));
            Assert.Same(Find(replay, host), Find(replay, Knowledge).AttachedTo);
        }

        GameCommand Move(string name, string current)
        {
            Save(current);
            attempted++;
            var mover = Find(live, name);
            return new ActivateAbilityCommand(mover.InstanceId, Assert.Single(mover.Abilities.OfType<ActivatedAbility>()).Id);
        }

        void Save(string name)
        {
            Assert.Same(Find(live, name), Find(live, Knowledge).AttachedTo);
            var roundTrip = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            saves.Add((roundTrip, Fingerprint(live), name));
        }
    }

    private static LiveTable Position(int seats)
    {
        var first = new Seat(Hand: [Knowledge], Battlefield: ["Island", "Island", Bear, SecondHost], Library: ScenarioKit.Library);
        var second = new Seat(Battlefield: ["Siege Mastodon"], Library: ScenarioKit.Library);
        var table = seats == 2 ? LiveTable.Create(first, second)
            : LiveTable.Create(first, second, new Seat(Library: ScenarioKit.Library), new Seat(Library: ScenarioKit.Library));
        table.KeepOpeningHands = true;
        AddMove("Refuse opposing host", "Siege Mastodon");
        AddMove("Attach to second host", SecondHost);
        return table;

        void AddMove(string name, string host)
        {
            var mover = new Artifact(name, "{1}");
            mover.AddAbility(new ActivatedAbility(mover, table.Alice, effects:
            [
                Effect.WithContext("Move the Aura", _ =>
                {
                    var aura = Find(table.Facade, Knowledge);
                    var candidate = Find(table.Facade, host);
                    if (AuraEnchant.CanEnchant(aura, candidate)) aura.AttachTo(candidate);
                }),
            ]));
            table.PlaceBuilt(table.Alice, mover);
        }
    }

    private static Permanent Find(GameFacade game, string name) =>
        (Permanent)game.Seats.SelectMany(seat => seat.Zones.Battlefield.GetCards()).Single(card => card.Name == name);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
