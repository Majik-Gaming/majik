using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Forks and replays a live combat.")]
public sealed class CombatKeywordFiringsInAGameTests
{
    [Theory]
    [InlineData("Rampage", "Frost Giant", 2)]
    [InlineData("Flanking", "Benalish Cavalry", -1)]
    public async Task AStackedFiringResolvesInAForkAndReplaysAtTheSameDecision(string keyword, string source, int delta)
    {
        const int seed = 70223;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var attacker = (Permanent)table.In(table.Alice, ZoneType.Battlefield, source);
        var blockers = table.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().ToArray();
        table.Attack.Add(attacker.InstanceId);
        foreach (var blocker in blockers) table.Blocks.Add((blocker.InstanceId, attacker.InstanceId));

        GameSnapshot? saved = null;
        SandboxGame? fork = null;
        string? atSave = null;
        ObjectRef? affected = null;
        var originalPower = 0;
        table.Observe = prompt =>
        {
            if (saved is not null || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || live.LiveStack.Top is not TriggeredAbility { TriggeringObject.Card: Permanent card } trigger
                || trigger.KeywordName != keyword) return;
            originalPower = card.GetEffectivePower();
            affected = card.Ref;
            saved = live.SaveSnapshot();
            atSave = Fingerprint(live);
            fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                live.LiveStack, live.Game.Services.TurnState, live.Game.Services.Cards);
        };

        await table.RunAsync(_ => null, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(fork);
        using (fork.Driver.Open())
        {
            var original = affected!.Value;
            var expected = (Permanent)fork.State.CardMap[original.CardId];
            await fork.Driver.PriorityRoundAsync();
            Assert.Empty(fork.Game.Services.Stack.GetAll());
            Assert.Equal(originalPower + delta, expected.GetEffectivePower());
        }

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(atSave, Fingerprint(replay));
        var firing = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal(keyword, firing.KeywordName);
        Assert.Equal(affected, firing.TriggeringObject?.Object);

        LiveTable Position()
        {
            var result = LiveTable.Create(new Seat(Battlefield: [source], Library: ["Wastes"]),
                new Seat(Battlefield: ["Grizzly Bears", "Runeclaw Bear"], Library: ["Wastes"]), new Seat(), new Seat());
            result.Seed = seed;
            result.KeepOpeningHands = true;
            return result;
        }

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }
}
