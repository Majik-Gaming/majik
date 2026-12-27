using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SharedKeywordsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopyReadsTheCopiersCreatures(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var first = Put(game, game.Alice, "Original recipient");
        var second = Put(game, game.Bob, "Copy recipient");
        Put(game, game.Alice, "Flyer", "Flying");
        Put(game, game.Bob, "Walker", "Islandwalk");
        await CastSharing(game, game.Alice, "Flying", "Landwalk");

        await ScenarioKit.CopyAndResolve(game, game.Bob, []);

        first.HasEffectiveKeyword("Flying").Should().BeTrue();
        first.HasEffectiveKeyword("Islandwalk").Should().BeFalse();
        second.HasEffectiveKeyword("Flying").Should().BeFalse();
        second.HasEffectiveKeyword("Islandwalk").Should().BeTrue();
    }

    [Fact]
    public async Task ForksCanResolveFromDifferentDonorsAndCarryTheirOwnGrants()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var recipient = Put(game, game.Alice, "Recipient");
        var donor = Put(game, game.Alice, "Flyer", "Flying");
        donor.AddAbility(new ProtectionAbility("green"));
        donor.AddAbility(new ProtectionAbility(new ProtectionQuality.FromPlayer(game.Bob), "chosen player"));
        await CastSharing(game, game.Alice, "Flying", "Protection");

        var different = Fork(game.Game);
        var unaffected = Fork(game.Game);
        different.State.IsComplete.Should().BeTrue();
        unaffected.State.IsComplete.Should().BeTrue();
        using (different.Driver.Open())
        {
            var forkDonor = (Permanent)different.State.CardMap[donor.InstanceId];
            forkDonor.ChangeController(different.Game.Players[1]);
            await different.Driver.PriorityRoundAsync();
            var forkRecipient = (Permanent)different.State.CardMap[recipient.InstanceId];
            forkRecipient.HasEffectiveKeyword("Flying").Should().BeFalse();
            forkRecipient.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
        }
        using (unaffected.Driver.Open()) await unaffected.Driver.PriorityRoundAsync();
        var forkOfResolved = Fork(unaffected.Game);
        forkOfResolved.State.IsComplete.Should().BeTrue();
        using (forkOfResolved.Driver.Open())
        {
            var forkRecipient = (Permanent)forkOfResolved.State.CardMap[recipient.InstanceId];
            forkRecipient.HasEffectiveKeyword("Flying").Should().BeTrue();
            var protections = forkRecipient.Abilities.OfType<ProtectionAbility>().ToArray();
            protections.Select(p => p.Quality).Should().BeEquivalentTo("green", "chosen player");
            protections.SelectMany(p => p.Qualities).OfType<ProtectionQuality.FromPlayer>()
                .Should().ContainSingle().Which.Player.Should().BeSameAs(forkOfResolved.Game.Players[1]);
            await forkOfResolved.Driver.RunTurnAsync(forkOfResolved.Game.Players[0], 2);
            forkRecipient.HasEffectiveKeyword("Flying").Should().BeFalse();
            forkRecipient.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
        }

        ((Permanent)unaffected.State.CardMap[recipient.InstanceId]).HasEffectiveKeyword("Flying").Should().BeTrue();
        game.Services.Stack.Count.Should().Be(1);
        donor.Controller.Should().BeSameAs(game.Alice);
        recipient.HasEffectiveKeyword("Flying").Should().BeFalse();

        static SandboxGame Fork(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(95),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
            EmbeddedCardRepository.Shared);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingAndReplayingRestoresTheResolvedGrants(int seats)
    {
        const int seed = 9501;
        const string spellName = "Share keywords fixture";
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, spellName);
        var recipient = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        table.KeepOpeningHands = true;
        GameSnapshot? saved = null;
        string? fingerprint = null;
        var cast = false;
        table.Observe = _ =>
        {
            if (saved is not null || spell.Zone != ZoneType.Graveyard || !recipient.HasEffectiveKeyword("Flying")) return;
            saved = facade.SaveSnapshot();
            fingerprint = StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        };
        await table.RunAsync(prompt =>
        {
            if (cast || prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) != true) return null;
            cast = true;
            return LiveTable.Cast(spell);
        }, maxTurns: 1);

        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var replayed = (Permanent)replay.Alice.Zones.Battlefield.CardsView.Single(card => card.InstanceId == recipient.InstanceId);
        replayed.HasEffectiveKeyword("Flying").Should().BeTrue();
        replayed.Abilities.OfType<ProtectionAbility>().Select(p => p.Quality).Should().Equal("red");
        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount).Should().Be(fingerprint);

        LiveTable Position()
        {
            var alice = new Seat(Battlefield: ["Grizzly Bears", "Wind Drake", "Silver Knight"]);
            var live = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            // Build this fixture for each game the same way that the replay builds its starting position.
            live.Facade.Place(live.Alice, MakeSpell(live.Alice, Sharing("Flying", "Protection")), ZoneType.Hand);
            return live;
        }
    }
}
