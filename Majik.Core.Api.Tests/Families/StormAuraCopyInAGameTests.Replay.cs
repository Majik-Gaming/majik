using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StormAuraCopyInAGameTests
{
    [Fact]
    public async Task SaveAndForkBetweenTwoResolvingCopiesPreserveTheirHosts()
    {
        const int seed = 6083;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var baubles = live.Alice.Zones.Hand.GetCards().Where(card => card.Name == "Mishra's Bauble").ToArray();
        var aura = table.In(table.Alice, ZoneType.Hand, Aura);
        table.TargetOrder.Enqueue(table.In(table.Alice, ZoneType.Battlefield, "Hill Giant").InstanceId);
        table.TargetOrder.Enqueue(table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        table.TargetOrder.Enqueue(table.In(table.Alice, ZoneType.Battlefield, "Wind Drake").InstanceId);
        GameSnapshot? saved = null;
        SandboxGame? fork = null;
        string? fingerprint = null;
        table.Observe = prompt =>
        {
            if (saved is not null || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || live.LiveStack.Count != 2 || !live.LiveStack.GetAll().OfType<Spell>().Any(spell => spell.IsCopy)
                || Auras(live.Alice).Count() != 1) return;
            saved = live.SaveSnapshot();
            fingerprint = Fingerprint(live);
            fork = SandboxGame.From(live.Seats, new GameRandom(seed),
                _ => new ScriptedAgent { PlainAnswers = true }, live.LiveStack, live.Services.TurnState, live.Services.Cards);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(baubles[0]), () => LiveTable.Cast(baubles[1]),
            () => LiveTable.Cast(aura)));

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(fork);
        Assert.True(fork.State.IsComplete);
        AssertWaiting(fork.Game.Players[0], fork.Game.Services.Stack);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(Hosts(live.Alice), Hosts(fork.Game.Players[0]));
        Assert.Equal(["Grizzly Bears", "Hill Giant", "Wind Drake"], Hosts(live.Alice));

        var serialized = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(serialized, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(fingerprint, Fingerprint(replay));
        AssertWaiting(replay.Alice, replay.LiveStack);

        static LiveTable Position()
        {
            var made = LiveTable.Create(new Seat(
                Hand: ["Mishra's Bauble", "Mishra's Bauble", Aura],
                Battlefield: ["Hill Giant", "Grizzly Bears", "Wind Drake", "Plains", "Plains", "Plains", "Plains"]),
                new Seat());
            made.Seed = seed;
            made.KeepOpeningHands = true;
            return made;
        }

        static IEnumerable<Permanent> Auras(Player player) =>
            player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.Name == Aura);

        static string[] Hosts(Player player) =>
            Auras(player).Select(card => Assert.IsAssignableFrom<Permanent>(card.Enchanted).Name)
                .Order(StringComparer.Ordinal).ToArray();

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

        static void AssertWaiting(Player player, Majik.Core.Stack.Stack stack)
        {
            var original = Assert.Single(stack.GetAll().OfType<Spell>(), spell => !spell.IsCopy);
            Assert.Null(Assert.IsAssignableFrom<Permanent>(original.Card).Enchanted);
            Assert.True(Assert.Single(Auras(player)).IsToken);
        }
    }
}
