using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PlayerAuraInAGameTests
{
    [Fact]
    public async Task APlayerAuraAndItsWaitingTriggerReplayWithTheSameHostAndDefender()
    {
        const int seed = 5086;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var facade = table.Facade;
        var aura = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Fixture);
        GameSnapshot? checkpoint = null;
        string? fingerprint = null;
        table.Observe = _ =>
        {
            if (checkpoint is not null || facade.LiveStack.GetAll().OfType<TriggeredAbility>()
                    .SingleOrDefault(firing => firing.Source == aura) is not { } firing) return;
            Assert.Same(table.Bob, firing.TriggeringPlayer);
            checkpoint = facade.SaveSnapshot();
            fingerprint = Fingerprint(facade);
        };

        await table.RunAsync(_ => null);
        Assert.Empty(table.Problems);
        Assert.NotNull(checkpoint);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(checkpoint))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(fingerprint, Fingerprint(replay));
        var source = Assert.IsAssignableFrom<Permanent>(
            Assert.Single(replay.Alice.Zones.Battlefield.GetCards(), card => card.InstanceId == aura.InstanceId));
        Assert.Same(replay.Bob, source.Enchanted);
        Assert.Same(replay.Bob, Assert.Single(replay.LiveStack.GetAll().OfType<TriggeredAbility>()).TriggeringPlayer);

        static LiveTable Position()
        {
            var made = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
            made.Seed = seed;
            made.KeepOpeningHands = true;
            var source = (Permanent)DefinitionBuild.Build(Generate("player", includeWitness: true), made.Alice);
            made.PlaceBuilt(made.Alice, source);
            source.AttachAura(made.Bob);
            var attacker = (Permanent)made.In(made.Alice, ZoneType.Battlefield, "Grizzly Bears");
            attacker.ClearSummoningSickness();
            made.AttackAnswer = prompt => prompt.PlayerId == made.Alice.Id
                ? new DeclareAttackersCommand([new(attacker.InstanceId, made.Bob.Id)]) : null;
            return made;
        }

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
    }
}
