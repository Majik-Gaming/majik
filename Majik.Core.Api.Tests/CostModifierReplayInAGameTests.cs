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
}
