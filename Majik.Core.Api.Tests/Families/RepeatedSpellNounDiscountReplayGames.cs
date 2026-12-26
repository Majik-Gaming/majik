using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.RepeatedSpellNounDiscountGames;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

[Trait("Category", "DeckCardBehaviour")]
public sealed class RepeatedSpellNounDiscountReplayGames
{
    private const int Seed = 196;
    private static LiveTable FourSeats() => LiveTable.Create(
        new Seat(Hand: [Worf], Battlefield: [Slinger, "Plains", "Plains"]),
        new Seat(Battlefield: [Grid]), new Seat(), new Seat());

    [Fact]
    public async Task LockedPriceSurvivesSaveAndReplayAtThePaymentPrompt()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = FourSeats().Facade;
        var originalPrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => originalPrompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed)).WaitAsync(HangGuard.Bound);
        var worf = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == Worf);
        var offer = await Next(originalPrompts);
        while (offer.LegalActions?.CastOptions?.SingleOrDefault(o => o.CardInstanceId == worf.InstanceId) is null)
            offer = await Answer(live, originalPrompts, offer, SnapshotReplayTests.NextCommand(live, offer));
        var price = offer.LegalActions!.CastOptions!.Single(o => o.CardInstanceId == worf.InstanceId);
        price.ManaCost.Should().Be("{1}{W}");
        var pay = await Answer(live, originalPrompts, offer, new CastSpellCommand(worf.InstanceId, [], null, null, price.Id));
        pay.ManaPayment!.TotalCost.Should().Be("{1}{W}");
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(saved, () => FourSeats().Facade,
            f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        var original = Fingerprint(live);
        var replayResult = await Finish(replay, replayPrompts, restored);
        Fingerprint(live).Should().Be(original);
        (await Finish(live, originalPrompts, pay)).Should().Be(replayResult);
    }

    [Fact]
    public async Task ALeavingBystanderDoesNotChangeTheLockedPrice()
    {
        var table = FourSeats();
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, Worf);
        Task? leaving = null;
        PromptDto? retired = null;
        table.CancelPrompt = p => ReferenceEquals(p, retired);
        table.Observe = p =>
        {
            if (p.ManaPayment?.SourceName != Worf) return;
            p.ManaPayment.TotalCost.Should().Be("{1}{W}");
            if (leaving is not null) return;
            retired = p;
            leaving = live.ConcedeAsync(live.Seats[2].Id);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));
        table.Problems.Should().BeEmpty();
        leaving.Should().NotBeNull();
        await leaving!.WaitAsync(HangGuard.Bound);
        spell.Zone.Should().Be(ZoneType.Battlefield);
        live.Seats[2].HasLost.Should().BeTrue();
        new[] { live.Seats[1].LifeTotal, live.Seats[3].LifeTotal }.Should().Equal(19, 19);
    }

    [Fact]
    public async Task ANestedForkCastsAtTheSamePriceWithoutChangingItsParents()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        game.Place(game.Bob, Grid);
        game.Place(you, Slinger);
        game.Place(you, "Plains");
        game.Place(you, "Plains");
        var spell = game.Place(you, Worf, ZoneType.Hand);
        var first = SandboxGame.From(game.Players, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: game.Services.Stack, liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        var nested = SandboxGame.From(first.State.Players, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: first.State.Stack, liveTurnState: first.State.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        var caster = nested.State.PlayerFor(first.State.PlayerFor(you));
        var card = nested.State.CardMap[spell.InstanceId];
        using (nested.Driver.Open())
        {
            nested.Driver.SetPosition(caster, 1, StepStateType.PreCombatMain);
            (await nested.Driver.ActAsync(caster, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
            nested.State.Stack!.Top.Should().BeOfType<Spell>().Which.TotalManaSpentThisCast.Should().Be(2);
            await nested.Driver.PriorityRoundAsync();
        }

        card.Zone.Should().Be(ZoneType.Battlefield);
        nested.State.Players.Skip(1).Select(player => player.LifeTotal).Should().Equal(19, 19, 19);
        first.State.CardMap[spell.InstanceId].Zone.Should().Be(ZoneType.Hand);
        spell.Zone.Should().Be(ZoneType.Hand);
        game.Players.Select(player => player.LifeTotal).Should().OnlyContain(life => life == 20);
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto pay)
    {
        pay.ManaPayment!.TotalCost.Should().Be("{1}{W}");
        var next = await Answer(game, prompts, pay, new ChooseManaCommand([]));
        while (game.LiveStack.Count > 0)
            next = await Answer(game, prompts, next, SnapshotReplayTests.NextCommand(game, next));
        game.Alice.Zones.Battlefield.GetCards().Should().Contain(c => c.Name == Worf);
        game.Seats.Skip(1).Select(p => p.LifeTotal).Should().Equal(19, 19, 19);
        return Fingerprint(game);
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
