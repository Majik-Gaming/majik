using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class NextCastCopyInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingBeforeTheCastAndDuringTheCopyRestoresTheSameOffer(int seats)
    {
        const int seed = 352984977;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var first = table.In(table.Alice, ZoneType.Hand, "Doublecast");
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        var counter = table.In(table.Bob, ZoneType.Hand, "Counterspell");
        GameSnapshot? beforeCast = null;
        GameSnapshot? saved = null;
        string? waitingState = null;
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
            if (prompt.LegalActions?.CastableCardIds.Contains(shock.InstanceId) != true || first.Zone != ZoneType.Graveyard)
                return null;
            beforeCast = live.SaveSnapshot();
            waitingState = Fingerprint(live);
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
        Assert.NotNull(beforeCast);
        Assert.NotNull(saved);
        Assert.NotNull(choice);
        Assert.Equal(18, live.Bob.LifeTotal);

        using var before = await Replay(beforeCast);
        Assert.Equal(waitingState, Fingerprint(before));
        Assert.Contains(before.Triggers.WaitingOrDelayed,
            trigger => trigger is Abilities.DelayedTriggeredAbility { ExpiresAtCleanup: true });

        var prompts = new List<PromptDto>();
        using var atChoice = await Replay(saved, game => game.SubscribePrompts(prompts.Add));
        var restored = prompts.Last();
        Assert.Equal(choice.PlayerId, restored.PlayerId);
        Assert.Equal(choice.Label, restored.Label);
        Assert.Equal(choice.PlayerCandidates?.Select(candidate => candidate.Id),
            restored.PlayerCandidates?.Select(candidate => candidate.Id));

        using var finished = await Replay(live.SaveSnapshot());
        Assert.Equal(Fingerprint(live), Fingerprint(finished));

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Doublecast", "Shock"], Battlefield: ["Mountain", "Mountain", "Mountain"]);
            var bob = new Seat(Hand: ["Counterspell"], Battlefield: ["Island", "Island"]);
            var scene = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
            scene.KeepOpeningHands = true;
            scene.Seed = seed;
            return scene;
        }

        async Task<GameFacade> Replay(GameSnapshot snapshot, Action<GameFacade>? attach = null)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade, attach).WaitAsync(HangGuard.Bound);
        }

        static string Fingerprint(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack,
            game.Triggers.PendingCount, includeStackIdentity: true);
    }

    [Fact]
    public async Task AForkMayRetargetTheCounteredCastEvenIfItsOriginalTargetAlsoLeft()
    {
        using var game = Table(4);
        await ScenarioKit.Cast(game, game.Alice, "Doublecast", "RR");
        await game.ResolveAsync();
        var other = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Dark Ritual", ZoneType.Hand), "B");
        var target = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        var original = await CannotBeCounteredGames.Cast(game, game.Alice,
            game.Place(game.Alice, "Counterspell", ZoneType.Hand), "UU", target);
        await CounterAbilityGame.PutPending(game, game.Alice);
        await ScenarioKit.Cast(game, game.Carol, "Counterspell", "UU", original);
        await ResolveTop();
        await ScenarioKit.Cast(game, game.Carol, "Counterspell", "UU", target);
        await ResolveTop();

        var fork = SandboxGame.From(game.Players, new GameRandom(19),
            _ => new ScriptedAgent { PlainAnswers = true, OtherTargets = request =>
                [Assert.Single(request.LegalCandidates.OfType<Spell>(), spell => spell.Id == other.Id)] },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var copies = new List<SpellCopiedEvent>();
        fork.Bus.Subscribe<SpellCopiedEvent>(copies.Add);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        var copy = Assert.IsType<Spell>(Assert.Single(copies).Spell);
        Assert.Equal(other.Id, Assert.IsType<Spell>(Assert.Single(copy.ChosenTargets)).Id);
        Assert.Same(other, game.Services.Stack.GetAll()[0]);

        async Task ResolveTop()
        {
            using var scope = game.Game.EnterScope();
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
        }
    }

    [Fact]
    public async Task AWaitingRegistrationAndItsCounteredCastCanBothBeForked()
    {
        using var game = Table(4);
        game.Place(game.Alice, "Swamp");
        var ritual = game.Place(game.Alice, "Dark Ritual", ZoneType.Hand);
        await ScenarioKit.Cast(game, game.Alice, "Doublecast", "RR");
        await game.ResolveAsync();
        var before = Fork(game.Game, redirect: false);
        Assert.True(before.State.IsComplete);
        var beforeYou = before.Game.Players[0];
        Assert.Contains(before.Game.Services.Triggers.WaitingOrDelayed,
            trigger => trigger is Abilities.DelayedTriggeredAbility { ExpiresAtCleanup: true }
                && trigger.Controller == beforeYou);
        var seen = new List<SpellCopiedEvent>();
        before.Bus.Subscribe<SpellCopiedEvent>(seen.Add);
        using (before.Driver.Open())
        {
            Assert.True(await before.Driver.ActAsync(beforeYou,
                new PriorityAction.CastSpell(before.State.CardMap[ritual.InstanceId], [])));
            await before.Driver.PriorityRoundAsync();
        }
        Assert.Same(beforeYou, Assert.Single(seen).Spell.Controller);

        var original = await CannotBeCounteredGames.Cast(game, game.Alice,
            game.Place(game.Alice, "Shock", ZoneType.Hand), "R", game.Bob);
        await CounterAbilityGame.PutPending(game, game.Alice);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
        Assert.Equal(ZoneType.Graveyard, original.Card.Zone);
        var fork = Fork(game.Game, redirect: false);
        var nested = Fork(fork.Game, redirect: true);
        foreach (var copy in new[] { nested, fork })
        {
            Assert.True(copy.State.IsComplete);
            using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(copy == nested ? 20 : 18, copy.Game.Players[1].LifeTotal);
            Assert.Equal(copy == nested ? 18 : 20, copy.Game.Players[2].LifeTotal);
            Assert.Equal(20, game.Bob.LifeTotal);
        }
        game.Script(game.Alice).QueueTargets([]);
        await game.ResolveAsync();
        Assert.Equal(18, game.Bob.LifeTotal);

        static SandboxGame Fork(Game.Game from, bool redirect) => SandboxGame.From(from.Players, new GameRandom(19),
            _ => new ScriptedAgent { PlainAnswers = true, OtherTargets = request => redirect
                ? [request.LegalCandidates.OfType<Players.Player>().Single(seat => seat.Id == from.Players[2].Id)]
                : [] },
            from.Services.Stack, from.Services.TurnState, EmbeddedCardRepository.Shared);
    }
}
