using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CopyTriggeringCastInAGameTests
{
    [Fact]
    public async Task ACopiedBlinkAsksForTheSagasReadAheadChapter()
    {
        const string sagaName = "The Elder Dragon War";
        var alice = new Seat(Hand: ["Dark Ritual", "Flicker of Fate"],
            Battlefield: [CardName, sagaName, "Hill Giant", "Swamp", "Plains", "Plains"]);
        var table = LiveTable.Create(alice, new Seat());
        using var live = table.Facade;
        var saga = (Permanent)table.In(table.Alice, ZoneType.Battlefield, sagaName);
        var oldObject = saga.Ref;
        var giant = table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var first = table.In(table.Alice, ZoneType.Hand, "Dark Ritual");
        var flicker = table.In(table.Alice, ZoneType.Hand, "Flicker of Fate");
        table.TargetOrder.Enqueue(giant.InstanceId);
        table.TargetOrder.Enqueue(saga.InstanceId);
        table.ModeAnswer = 1;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(first), () => LiveTable.Cast(flicker)));

        Assert.Empty(table.Problems);
        var chapter = Assert.Single(table.Prompts, prompt => prompt.Label?.Contains("Read ahead", StringComparison.Ordinal) == true);
        Assert.Equal(table.Alice.Id, chapter.PlayerId);
        Assert.NotEqual(oldObject, saga.Ref);
        Assert.Equal(2, saga.SagaState!.LoreCounters);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplayRestoresTheRetargetOfferForTheCounteredCast(int seats)
    {
        const int seed = 352984977;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var first = table.In(table.Alice, ZoneType.Hand, "Dark Ritual");
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        var counter = table.In(table.Bob, ZoneType.Hand, "Counterspell");
        GameSnapshot? saved = null;
        PromptDto? choice = null;
        table.TargetAnswer = prompt =>
        {
            if (prompt.PlayerId != live.Alice.Id || shock.Zone != ZoneType.Graveyard) return null;
            choice = prompt;
            saved = live.SaveSnapshot();
            return new ChooseTargetsCommand([]);
        };
        await table.RunAsync(prompt =>
        {
            if (prompt.LegalActions?.CastableCardIds.Contains(first.InstanceId) == true) return LiveTable.Cast(first);
            if (prompt.LegalActions?.CastableCardIds.Contains(shock.InstanceId) != true) return null;
            table.TargetOrder.Enqueue(live.Bob.Id);
            return LiveTable.Cast(shock);
        }, prompt =>
        {
            if (prompt.LegalActions?.CastableCardIds.Contains(counter.InstanceId) != true
                || live.LiveStack.GetAll().OfType<Spell>().FirstOrDefault(spell => spell.Card == shock) is not { } cast)
                return null;
            table.TargetOrder.Enqueue(cast.Id);
            return LiveTable.Cast(counter);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(choice);
        Assert.Equal(18, live.Bob.LifeTotal);

        var prompts = new List<PromptDto>();
        using var atChoice = await Replay(saved, game => game.SubscribePrompts(prompts.Add));
        var restored = prompts.Last();
        Assert.Equal(choice.PlayerId, restored.PlayerId);
        Assert.Equal(choice.Label, restored.Label);
        Assert.Equal(choice.PlayerCandidates?.Select(candidate => candidate.Id),
            restored.PlayerCandidates?.Select(candidate => candidate.Id));

        using var finished = await Replay(live.SaveSnapshot());
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount, includeStackIdentity: true),
            StateFingerprint.Of(finished.Seats, finished.LiveStack, finished.Triggers.PendingCount, includeStackIdentity: true));

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Dark Ritual", "Shock"], Battlefield: [CardName, "Swamp", "Mountain"]);
            var bob = new Seat(Hand: ["Counterspell"], Battlefield: ["Island", "Island"]);
            var scene = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
            scene.KeepOpeningHands = true;
            return scene;
        }

        async Task<GameFacade> Replay(GameSnapshot snapshot, Action<GameFacade>? attach = null)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade, attach).WaitAsync(HangGuard.Bound);
        }
    }
}
