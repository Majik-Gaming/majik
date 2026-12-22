using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Project item 349703116, slice 2 — CR 601.2g-h: the player chooses which
/// floating mana pays a spell when the choice changes how much of it came from
/// a Treasure ("mana from a Treasure was spent to cast it").
/// </summary>
public sealed class TreasureManaChoiceInAGameTests
{
    private static async Task<Permanent> FloatTreasureAsync(TestGame game, Player player, ManaColor color)
    {
        var treasure = (Permanent)TokenFactory.CreateTreasure(player);
        if (treasure.Zone != ZoneType.Battlefield) game.Place(player, treasure);
        var ability = treasure.Abilities.OfType<IManaAbility>()
            .First(a => ManaUnit.Of(a.ManaGenerated, default, ManaDuration.Step).Single().Color == color);
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(treasure, ability))).Should().BeTrue();
        return treasure;
    }

    private static Spell OnTheStack(TestGame game, ICard card) =>
        game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.Card == card).Subject;

    private static PaymentAnswer Spending(PaymentRequest request, bool treasure)
    {
        var pool = request.Context.Payer.ManaPool.Units;
        var green = pool.First(u => u.Color == ManaColor.Green && u.Treasure == treasure);
        var other = pool.First(u => u.Color == ManaColor.Colorless);
        return PaymentAnswer.Of(new PaymentPlan(
            [], [new(green, CostSymbol.Of(ManaColor.Green)), new(other, CostSymbol.Generic)], []));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FloatingManaFromATreasureAndNot_ThePlayerChoosesWhichPays(bool treasure)
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        await FloatTreasureAsync(game, game.Alice, ManaColor.Green);
        game.AddMana(game.Alice, "1G");
        game.Script(game.Alice).QueueMana(request => Spending(request, treasure));

        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();

        game.Script(game.Alice).PaymentsAsked.Should().ContainSingle();
        OnTheStack(game, bears).ManaSpent.Treasure.Should().Be(treasure ? 1 : 0);
        game.Alice.ManaPool.Units.Should().ContainSingle().Which.Treasure.Should().Be(!treasure);
    }

    // Every way of paying spends the same amount of Treasure mana: no question.
    [Theory]
    [InlineData("Savannah Lions", "WWW", false)] // no Treasure mana floating
    [InlineData("Grizzly Bears", "G", true)] // two units, both spent
    public async Task NoChoiceThatChangesTheTreasureSpend_IsNotAsked(string name, string other, bool treasure)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        if (treasure) await FloatTreasureAsync(game, game.Alice, ManaColor.Green);
        game.AddMana(game.Alice, other);

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();

        game.Script(game.Alice).PaymentsAsked.Should().BeEmpty();
    }

    // The surplus is Treasure mana that can pay nothing of the cost.
    [Fact]
    public async Task TreasureManaThatCannotPay_IsNotAsked()
    {
        using var game = new TestGame();
        var lions = game.Place(game.Alice, "Savannah Lions", ZoneType.Hand);
        await FloatTreasureAsync(game, game.Alice, ManaColor.Green);
        game.AddMana(game.Alice, "WW");

        (await game.CastAsync(game.Alice, lions)).Should().BeTrue();

        game.Script(game.Alice).PaymentsAsked.Should().BeEmpty();
        OnTheStack(game, lions).ManaSpent.Treasure.Should().Be(0);
    }

    // CR 732.1: backing out at the choice rewinds the cast; nothing is spent.
    [Fact]
    public async Task CancellingTheChoice_SpendsNothing()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        await FloatTreasureAsync(game, game.Alice, ManaColor.Green);
        game.AddMana(game.Alice, "1G");
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);

        await FluentActions.Awaiting(() => game.CastAsync(game.Alice, bears))
            .Should().ThrowAsync<CastCancelledException>();

        bears.Zone.Should().Be(ZoneType.Hand);
        game.Alice.ManaPool.Total.Should().Be(3);
    }

    // A bot's pick of sources would tap more; the floating mana already pays.
    [Fact]
    public async Task ABot_PaysFromTheFloatingMana_AndTapsNothing()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var forests = new[] { (Permanent)game.Place(game.Alice, "Forest"), (Permanent)game.Place(game.Alice, "Forest") };
        await FloatTreasureAsync(game, game.Alice, ManaColor.Green);
        game.AddMana(game.Alice, "1G");
        game.SetAgent(game.Alice, new HeuristicBotAgent());

        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();

        forests.Should().OnlyContain(f => !f.IsTapped);
        game.Alice.ManaPool.Total.Should().Be(1);
    }

    // CR 601.2h applies to a spell cast while something resolves too: a cost
    // increase on a cascade's free cast.
    [Fact]
    public async Task ATaxedCascadeCast_AsksWhichFloatingManaPays()
    {
        using var game = new TestGame();
        var elf = game.Place(game.Alice, "Bloodbraid Elf", ZoneType.Hand);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.AddMana(game.Alice, "2RG");
        (await game.CastAsync(game.Alice, elf)).Should().BeTrue();
        game.Place(game.Bob, "Sphere of Resistance");
        await FloatTreasureAsync(game, game.Alice, ManaColor.Green);
        game.AddMana(game.Alice, "1");
        game.Script(game.Alice).QueueYesNo(true);
        var chosen = false;
        game.Script(game.Alice).QueueMana(request =>
        {
            chosen = true;
            var unit = request.Context.Payer.ManaPool.Units.Single(u => u.Treasure);
            return PaymentAnswer.Of(new PaymentPlan([], [new(unit, CostSymbol.Generic)], []));
        });

        await game.ResolveAsync();

        chosen.Should().BeTrue();
        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.Should().BeOfType<Creature>().Which.ManaSpent.Treasure.Should().Be(1);
    }

    // The prompt names each unit, says which a Treasure made, and a plan naming
    // that key spends it; the recording replays it, also without the new field.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePromptMarksTreasureMana_AndARecordedChoiceReplays(bool treasure)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        await FloatTreasureAsync(game, payer, ManaColor.Green);
        game.AddMana(payer, "G");
        var request = TestPayments.Request(payer, "G");
        var context = game.Context();
        var remote = new RemoteAgent(payer, _ => null);
        var log = new List<BotDecisionRecord>();
        var recording = new RecordingPlayerAgent(remote, record =>
        {
            log.Add(record);
            return Task.CompletedTask;
        });

        var pending = recording.ChoosePaymentAsync(context, request);
        var units = remote.PendingPayload!.ManaPayment!.Units!;
        units.Should().HaveCount(2);
        var json = JsonSerializer.Serialize(units);
        json.Split("\"Treasure\"").Should().HaveCount(2, "the field is left out when false");
        remote.Submit(new ChooseManaCommand([], Plan: new PaymentPlanDto(
            [], [new(units.Single(u => u.Treasure == treasure).Key, "{G}")])) { PlayerId = payer.Id });
        var live = await pending.WaitAsync(HangGuard.Bound);
        live.Plan!.Assignments.Single().Unit.Treasure.Should().Be(treasure);

        var recorded = JsonSerializer.Serialize(log.Should().ContainSingle().Subject);
        var replayed = BotDecisionCodec.DecodePayment(
            JsonSerializer.Deserialize<BotDecisionRecord>(recorded)!.Payload, context, request);
        replayed.Plan!.Assignments.Should().Equal(live.Plan.Assignments);

        // A log written before the field existed still reads.
        var old = JsonSerializer.Deserialize<BotDecisionRecord>(recorded.Replace(",\"Treasure\":true", ""))!;
        BotDecisionCodec.DecodePayment(old.Payload, context, request).Plan!.Assignments.Should().ContainSingle();
    }

    // The desktop client names sources, never units: "auto-pay" is an empty
    // list, which pays from the floating mana and taps nothing.
    [Fact]
    public async Task TheClientsAutoPay_PaysFromTheFloatingMana()
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var forest = (Permanent)game.Place(payer, "Forest");
        await FloatTreasureAsync(game, payer, ManaColor.Green);
        game.AddMana(payer, "G");
        var request = TestPayments.Request(payer, "G");
        var remote = new RemoteAgent(payer, _ => null);

        var pending = remote.ChoosePaymentAsync(game.Context(), request);
        remote.Submit(new ChooseManaCommand([]) { PlayerId = payer.Id });
        var answer = await pending.WaitAsync(HangGuard.Bound);

        request.Check(answer).Should().BeNull();
        (await Payment.ExecuteAsync(request.Cost, answer.Plan ?? request.Proposal!, request.Context, game.Context()))
            .Paid.Should().BeTrue();
        forest.IsTapped.Should().BeFalse();
        payer.ManaPool.Total.Should().Be(1);
    }
}
