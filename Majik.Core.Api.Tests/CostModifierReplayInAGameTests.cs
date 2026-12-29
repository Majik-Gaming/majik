using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public partial class FactorySpellsInAGameTests
{
    [Theory]
    [InlineData("Defense Grid", false, "Lightning Bolt", "{3}{R}", 4)]
    [InlineData("Goblin Electromancer", true, "Searing Spear", "{R}", 1)]
    [InlineData("Chill", false, "Lightning Bolt", "{2}{R}", 3)]
    [InlineData("Helm of Awakening", true, "Searing Spear", "{R}", 1)]
    public async Task CostModifier_ReplayBeforeTheCast_ReconstructsPriceAndPayment(
        string source, bool controlled, string spell, string price, int mana)
    {
        GameFacade Position() => Build(new Seat
        {
            Hand = [spell], Lands = Lands(CardSubtype.Mountain, mana), Battlefield = controlled ? [source] : [],
        }, new Seat { Battlefield = controlled ? [] : [source] }).Facade;

        // StateFingerprint includes instance ids. Seed both deck builds as well as the shuffle.
        using var originalIds = DeterministicIdScope.Push(new DeterministicIdSource(19));
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using (original.SubscribePrompts(p => prompts.Writer.TryWrite(p)))
        {
            await original.StartFullGameAsync(firstPlayerSlot: 1, rng: new GameRandom(19)).WaitAsync(HangGuard.Bound);
            while (true)
            {
                var p = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (p.LegalActions is not null)
                {
                    p.PlayerId.Should().Be(original.Bob.Id);
                    break;
                }
                p.ExpectedKinds.Should().Contain(nameof(MulliganCommand));
                await original.SubmitAsync(new MulliganCommand(true) { PlayerId = p.PlayerId }).WaitAsync(HangGuard.Bound);
            }
        }

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(19));
        using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), Position).WaitAsync(HangGuard.Bound);
        var before = Fingerprint(original);
        var result = await Finish(replay);
        Fingerprint(original).Should().Be(before);
        (await Finish(original)).Should().Be(result);

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

        async Task<string> Finish(GameFacade game)
        {
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var sub = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
            async Task<PromptDto> Answer(Guid seat, GameCommand answer)
            {
                await game.SubmitAsync(answer with { PlayerId = seat }).WaitAsync(HangGuard.Bound);
                return await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            }

            var offer = await Answer(game.Bob.Id, new PassPriorityCommand());
            var bolt = game.Alice.Zones.Hand.GetCards().Single(c => c.Name == spell);
            var option = offer.LegalActions!.CastOptions!.Single(o => o.CardInstanceId == bolt.InstanceId);
            option.ManaCost.Should().Be(price);
            var targets = await Answer(game.Alice.Id, new CastSpellCommand(bolt.InstanceId, [], null, null, option.Id));
            targets.ExpectedKinds.Should().Contain(nameof(ChooseTargetsCommand));
            var payment = await Answer(game.Alice.Id, new ChooseTargetsCommand([game.Bob.Id]));
            payment.ManaPayment!.TotalCost.Should().Be(price);
            var next = await Answer(game.Alice.Id, new ChooseManaCommand([]));
            while (game.LiveStack.Count > 0)
                next = await Answer(next.PlayerId, new PassPriorityCommand());
            LandsTapped(game.Alice).Should().Be(mana);
            game.Bob.LifeTotal.Should().Be(17);
            return Fingerprint(game);
        }
    }

    /// <summary>#5653 — the turn's history is replayed, not saved: a game saved after its first creature spell
    /// (Memnite, on the stack) offers and charges the next one in full under Conduit of Ruin, as the original
    /// does (CR 601.2f, 601.2i).</summary>
    [Fact]
    public async Task CostModifier_ReplayAfterACast_KeepsTheTurnsHistory()
    {
        GameFacade Position() => Build(new Seat
        {
            Hand = ["Memnite", "Grizzly Bears"], Battlefield = ["Conduit of Ruin"], Lands = Lands(CardSubtype.Forest, 2),
        }, new Seat()).Facade;

        using var originalIds = DeterministicIdScope.Push(new DeterministicIdSource(23));
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using (original.SubscribePrompts(p => prompts.Writer.TryWrite(p)))
        {
            await original.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(23)).WaitAsync(HangGuard.Bound);
            var cast = false;
            while (true)
            {
                var p = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                GameCommand answer;
                if (p.ExpectedKinds.Contains(nameof(MulliganCommand))) answer = new MulliganCommand(true);
                else if (p.ManaPayment is not null) answer = new ChooseManaCommand([]);
                else if (cast && p.PlayerId == original.Bob.Id && original.LiveStack.Count == 1) break;
                else if (!cast && p.PlayerId == original.Alice.Id
                    && p.LegalActions?.CastOptions?.FirstOrDefault(o => Named(original, o, "Memnite")) is { } memnite)
                {
                    cast = true;
                    answer = new CastSpellCommand(memnite.CardInstanceId, [], null, null, memnite.Id);
                }
                else answer = new PassPriorityCommand();
                await original.SubmitAsync(answer with { PlayerId = p.PlayerId }).WaitAsync(HangGuard.Bound);
            }
        }

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(23));
        using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), Position).WaitAsync(HangGuard.Bound);
        var result = await Finish(replay);
        (await Finish(original)).Should().Be(result);

        static bool Named(GameFacade game, CastOptionDto option, string name) =>
            game.Alice.Zones.Hand.GetCards().Any(c => c.InstanceId == option.CardInstanceId && c.Name == name);

        static async Task<string> Finish(GameFacade game)
        {
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var sub = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
            async Task<PromptDto> Answer(Guid seat, GameCommand answer)
            {
                await game.SubmitAsync(answer with { PlayerId = seat }).WaitAsync(HangGuard.Bound);
                return await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            }

            var offer = await Answer(game.Bob.Id, new PassPriorityCommand());
            offer.PlayerId.Should().Be(game.Alice.Id);
            game.LiveStack.Count.Should().Be(0, "Memnite resolved");
            var option = offer.LegalActions!.CastOptions!.Single(o => Named(game, o, "Grizzly Bears") && o.Kind == "Normal");
            option.ManaCost.Should().Be("{1}{G}", "Memnite was the turn's first creature spell");
            var payment = await Answer(game.Alice.Id, new CastSpellCommand(option.CardInstanceId, [], null, null, option.Id));
            payment.ManaPayment!.TotalCost.Should().Be("{1}{G}");
            var next = await Answer(game.Alice.Id, new ChooseManaCommand([]));
            while (game.LiveStack.Count > 0)
                next = await Answer(next.PlayerId, new PassPriorityCommand());
            LandsTapped(game.Alice).Should().Be(2);
            game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Grizzly Bears").Should().Be(1);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    /// <summary>#5654 — a game saved after a card was cycled offers and charges Hollow One {3}, as the original
    /// does (CR 601.2f, 702.29a).</summary>
    [Fact]
    public async Task CostModifier_ReplayAfterADiscard_KeepsTheTurnsDiscards()
    {
        GameFacade Position() => Build(new Seat
        {
            Hand = ["Street Wraith", "Hollow One"], Lands = Lands(CardSubtype.Forest, 3),
        }, new Seat()).Facade;

        using var originalIds = DeterministicIdScope.Push(new DeterministicIdSource(29));
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using (original.SubscribePrompts(p => prompts.Writer.TryWrite(p)))
        {
            await original.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(29)).WaitAsync(HangGuard.Bound);
            var cycled = false;
            while (true)
            {
                var p = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                GameCommand answer;
                if (p.ExpectedKinds.Contains(nameof(MulliganCommand))) answer = new MulliganCommand(true);
                else if (cycled && p.PlayerId == original.Bob.Id && original.LiveStack.Count == 1) break;
                else if (!cycled && p.PlayerId == original.Alice.Id && original.CurrentPhase == Majik.Core.StateMachine.StepStateType.PreCombatMain
                    && p.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.Kind == "Activated") is { } cycling)
                {
                    cycled = true;
                    answer = new ActivateAbilityCommand(cycling.PermanentInstanceId, cycling.AbilityId);
                }
                else answer = new PassPriorityCommand();
                await original.SubmitAsync(answer with { PlayerId = p.PlayerId }).WaitAsync(HangGuard.Bound);
            }
        }

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(29));
        using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), Position).WaitAsync(HangGuard.Bound);
        var result = await Finish(replay);
        (await Finish(original)).Should().Be(result);

        static async Task<string> Finish(GameFacade game)
        {
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var sub = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
            async Task<PromptDto> Answer(Guid seat, GameCommand answer)
            {
                await game.SubmitAsync(answer with { PlayerId = seat }).WaitAsync(HangGuard.Bound);
                return await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            }

            var offer = await Answer(game.Bob.Id, new PassPriorityCommand());
            offer.PlayerId.Should().Be(game.Alice.Id);
            game.LiveStack.Count.Should().Be(0, "the cycling ability resolved");
            var hollow = game.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Hollow One");
            var option = offer.LegalActions!.CastOptions!.Single(o => o.CardInstanceId == hollow.InstanceId && o.Kind == "Normal");
            option.ManaCost.Should().Be("{3}", "Street Wraith was discarded");
            var payment = await Answer(game.Alice.Id, new CastSpellCommand(hollow.InstanceId, [], null, null, option.Id));
            payment.ManaPayment!.TotalCost.Should().Be("{3}");
            var next = await Answer(game.Alice.Id, new ChooseManaCommand([]));
            while (game.LiveStack.Count > 0)
                next = await Answer(next.PlayerId, new PassPriorityCommand());
            LandsTapped(game.Alice).Should().Be(3);
            game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Hollow One").Should().Be(1);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
        }
    }
}
