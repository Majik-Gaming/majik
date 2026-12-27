using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ActivatedNextCastCopyInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForksBeforeAndAfterTheCastCanChooseADifferentCopyTarget(bool cast)
    {
        using var game = Table(4);
        var post = Install(game, 3);
        game.Place(game.Alice, "Mountain");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        Assert.True(await Activate(game, post));
        await game.ResolveAsync();
        if (cast) Assert.True(await game.CastAsync(game.Alice, shock, game.Bob));

        var answers = new ScriptedAgent { PlainAnswers = true };
        var fork = SandboxGame.From(game.Players, new GameRandom(19),
            player => player.Id == game.Alice.Id ? answers : new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var (you, victim, other) = (fork.State.Players[0], fork.State.Players[1], fork.State.Players[2]);
        if (!cast) answers.QueueTargets([victim]);
        answers.QueueTargets([other]);
        using (fork.Driver.Open())
        {
            if (!cast)
                Assert.True(await fork.Driver.ActAsync(you,
                    new PriorityAction.CastSpell(fork.State.CardMap[shock.InstanceId], [])));
            await fork.Driver.PriorityRoundAsync();
        }
        Assert.Equal(18, victim.LifeTotal);
        Assert.Equal(18, other.LifeTotal);
        Assert.Equal(1, Charges((Permanent)fork.State.CardMap[post.InstanceId]));
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(0, Charges(post));

        if (!cast) Assert.True(await game.CastAsync(game.Alice, shock, game.Bob));
        game.Script(game.Alice).QueueTargets([]);
        await game.ResolveAsync();
        Assert.Equal(16, game.Bob.LifeTotal);
        Assert.Equal(20, game.Carol.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplayAfterPaymentRestoresThePendingActivationAndTheSameOffer(int seats)
    {
        const int seed = 42921;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var post = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Post);
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        GameSnapshot? paid = null;
        string? paidState = null;
        PromptDto? paidPrompt = null;
        (Guid Id, Guid Controller)? pending = null;
        var activated = false;
        var offered = false;
        await table.RunAsync(prompt =>
        {
            if (!activated && prompt.LegalActions?.ActivatableAbilities.Any(ability => ability.PermanentInstanceId == post.InstanceId) == true)
            {
                activated = true;
                return new ActivateAbilityCommand(post.InstanceId, Assert.Single(post.Abilities.OfType<ActivatedAbility>()).Id);
            }
            if (live.LiveStack.Top is StackActivation activation && paid is null)
            {
                Assert.Equal(0, Charges(post));
                pending = (activation.Id, activation.Controller.Id);
                paid = live.SaveSnapshot();
                paidPrompt = prompt;
                paidState = Fingerprint(live);
            }
            if (paid is null || !live.LiveStack.IsEmpty
                || prompt.LegalActions?.CastableCardIds.Contains(shock.InstanceId) != true) return null;
            offered = true;
            table.TargetOrder.Enqueue(live.Bob.Id);
            return LiveTable.Cast(shock);
        });
        Assert.Empty(table.Problems);
        Assert.True(offered);
        Assert.Equal(16, live.Bob.LifeTotal);
        Assert.NotNull(paid);
        Assert.NotNull(paidPrompt);

        var prompts = new List<PromptDto>();
        using var replay = await Restore(paid, g => g.SubscribePrompts(prompts.Add));
        var restored = Assert.IsType<StackActivation>(replay.LiveStack.Top);
        Assert.Equal(pending, (restored.Id, restored.Controller.Id));
        Assert.Equal(paidState, Fingerprint(replay));
        Assert.Equal(paidPrompt.PlayerId, prompts.Last().PlayerId);
        Assert.Equal(paidPrompt.LegalActions?.CastableCardIds, prompts.Last().LegalActions?.CastableCardIds);
        using var finished = await Restore(live.SaveSnapshot());
        Assert.Equal(Fingerprint(live), Fingerprint(finished));

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Shock"], Battlefield: [Post, "Mountain"]);
            var bob = new Seat();
            var scene = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
            scene.KeepOpeningHands = true;
            scene.Seed = seed;
            ((Permanent)scene.In(scene.Alice, ZoneType.Battlefield, Post)).Counters.Add(CounterType.Charge, 3);
            return scene;
        }

        async Task<GameFacade> Restore(GameSnapshot snapshot, Action<GameFacade>? attach = null)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade, attach).WaitAsync(HangGuard.Bound);
        }

        static string Fingerprint(GameFacade facade) => StateFingerprint.Of(facade.Seats, facade.LiveStack,
            facade.Triggers.PendingCount, includeStackIdentity: true);
    }
}
