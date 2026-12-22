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

    // Item 351028906, slice 1: the prompt says which floating units may pay and
    // each way to pay, so a client offers the choice without working out rules.
    [Fact]
    public async Task ThePromptSaysWhichFloatingManaTheChoiceIsBetween()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        await FloatTreasureAsync(game, game.Alice, ManaColor.Green);
        game.AddMana(game.Alice, "1G");
        var remote = new RemoteAgent(game.Alice, _ => null);
        game.SetAgent(game.Alice, remote);

        var cast = game.CastAsync(game.Alice, bears);
        var json = JsonSerializer.SerializeToElement(remote.PendingPayload!.ManaPayment!);
        remote.Submit(new ChooseManaCommand([]) { PlayerId = game.Alice.Id });
        (await cast.WaitAsync(HangGuard.Bound)).Should().BeTrue();

        json.TryGetProperty("FloatingChoice", out var choice).Should().BeTrue();
        choice.GetProperty("Units").GetArrayLength().Should().Be(3);
        choice.GetProperty("Costs").EnumerateArray().Should().ContainSingle()
            .Which.EnumerateArray().Select(s => s.GetString()).Should().Equal("{G}", "{1}");
    }

    // CR 601.2h, 107.4e, 107.4h, 106.6, 609.4b — on random small pools the field
    // is set exactly when two payments the judge accepts spend different amounts
    // of Treasure mana, and every payment built from it is one the judge accepts.
    [Theory]
    [InlineData("1")]
    [InlineData("G")]
    [InlineData("1G")]
    [InlineData("GG")]
    [InlineData("2")]
    [InlineData("C1")]
    [InlineData("S1")]
    [InlineData("{2/W}")]
    [InlineData("{G/W}{2/G}")]
    [InlineData("{G/P}")]
    public void TheFloatingChoice_AgreesWithThePaymentJudge(string written)
    {
        var random = new System.Random(7);
        ManaColor[] colors = [ManaColor.White, ManaColor.Green, ManaColor.Colorless];
        for (var trial = 0; trial < 150; trial++)
        {
            using var game = new TestGame();
            var payer = game.Alice;
            var spell = game.Place(payer, "Lightning Bolt", ZoneType.Hand);
            var ziggurat = (Permanent)game.Place(payer, "Ancient Ziggurat"); // creature spells only
            var restriction = ziggurat.Abilities.OfType<ManaAbility>().First().SpendRestriction;
            if (trial % 3 == 0)
                game.Services.Replacements.Register(new Majik.Core.Effects.ReplaceColoredMana(payer, ManaColor.White));
            for (var n = random.Next(0, 6); n > 0; n--)
            {
                var color = colors[random.Next(colors.Length)];
                payer.DepositMana(ManaCost.Parse(color == ManaColor.White ? "W" : color == ManaColor.Green ? "G" : "C"),
                    default, ManaDuration.Step, random.Next(5) == 0 ? restriction : null,
                    snow: random.Next(3) == 0, treasure: random.Next(2) == 0);
            }
            var request = TestPayments.Request(payer, written, spell);
            var pool = payer.ManaPool.Units;
            var ways = written == "{G/P}" ? [] :
                request.Cost.Match.ForPaymentBy(payer).HybridResolutions().Select(plain => Symbols(plain)).ToList();

            var spent = new HashSet<int>();
            for (var set = 0; set < 1 << pool.Length; set++)
            {
                var chosen = pool.Where((_, i) => (set & (1 << i)) != 0).ToList();
                if (ways.Any(way => Accepted(request, chosen, way))) spent.Add(chosen.Count(u => u.Treasure));
            }

            var choice = request.FloatingChoice;
            var board = written + ": " + string.Join(", ", pool.Select(u =>
                $"{u.Color} snow={u.Snow} treasure={u.Treasure} restricted={u.Restriction is not null}"));
            (choice is not null).Should().Be(spent.Count > 1, board);
            if (choice is null) continue;
            choice.Units.Should().BeEquivalentTo(pool.Where(u => u.CanSpendOn(request.Cost.Spend)).Distinct(), board);
            var usable = pool.Where(u => choice.Units.Contains(u)).ToList();
            foreach (var way in choice.Costs)
            {
                Enumerable.Range(0, 1 << usable.Count)
                    .Any(set => Accepted(request, usable.Where((_, i) => (set & (1 << i)) != 0).ToList(), way))
                    .Should().BeTrue(board);
            }
            // Nothing the judge accepts is missing from the listed ways.
            foreach (var way in ways.Where(way => Enumerable.Range(0, 1 << usable.Count)
                         .Any(set => Accepted(request, usable.Where((_, i) => (set & (1 << i)) != 0).ToList(), way))))
                choice.Costs.Should().Contain(listed => listed.SequenceEqual(way), board);
        }

        static IReadOnlyList<CostSymbol> Symbols(ManaCost plain) =>
        [
            .. Enumerable.Repeat(CostSymbol.Of(ManaColor.White), plain.White),
            .. Enumerable.Repeat(CostSymbol.Of(ManaColor.Green), plain.Green),
            .. Enumerable.Repeat(CostSymbol.Colorless, plain.Colorless),
            .. Enumerable.Repeat(CostSymbol.Snow, plain.Snow),
            .. Enumerable.Repeat(CostSymbol.Generic, plain.PlainGeneric),
        ];

        // Every way to give these units, all of them, to these symbols.
        static bool Accepted(PaymentRequest request, List<ManaUnit> units, IReadOnlyList<CostSymbol> way)
        {
            if (units.Count != way.Count) return false;
            return Give(0, []);

            bool Give(int symbol, List<int> used)
            {
                if (symbol == way.Count)
                    return Payment.Validate(request.Cost,
                        new PaymentPlan([], [.. used.Select((u, i) => new UnitAssignment(units[u], way[i]))], []),
                        request.Context).IsValid;
                for (var u = 0; u < units.Count; u++)
                {
                    if (used.Contains(u) || !way[symbol].IsPaidBy(units[u])) continue;
                    used.Add(u);
                    var found = Give(symbol + 1, used);
                    used.RemoveAt(used.Count - 1);
                    if (found) return true;
                }
                return false;
            }
        }
    }

    // Both new fields are left out when they say nothing, and a prompt saved
    // before they existed still reads. CR 500.5: mana that stays says how long.
    [Fact]
    public async Task TheNewFields_AreLeftOutWhenNull_AndOldPromptsRead()
    {
        using var game = new TestGame();
        var payer = game.Alice;
        game.AddMana(payer, "G");
        payer.AddManaToPool(ManaCost.Parse("R"), lasts: ManaDuration.Turn);
        payer.AddManaToPool(ManaCost.Parse("W"), lasts: ManaDuration.Combat);
        var remote = new RemoteAgent(payer, _ => null);

        var pending = remote.ChoosePaymentAsync(game.Context(), TestPayments.Request(payer, "G"));
        var prompt = remote.PendingPayload!.ManaPayment!;
        remote.Submit(new ChooseManaCommand([]) { PlayerId = payer.Id });
        await pending.WaitAsync(HangGuard.Bound);

        prompt.FloatingChoice.Should().BeNull();
        prompt.Units!.Select(u => (u.Mana, u.Lasts)).Should().BeEquivalentTo(
            [("{G}", (string?)null), ("{R}", "Turn"), ("{W}", "Combat")]);
        var json = JsonSerializer.Serialize(prompt);
        json.Should().NotContain("FloatingChoice");
        json.Split("\"Lasts\"").Should().HaveCount(3);
        var read = JsonSerializer.Deserialize<ManaPaymentViewDto>(json)!;
        read.FloatingChoice.Should().BeNull();
        read.Units!.Select(u => u.Lasts).Should().Equal(prompt.Units!.Select(u => u.Lasts));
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

    // CR 601.2g-h: the prompt always has an answer for a seat that cannot name
    // units: auto-pay is offered, pays the spell and gives up nothing on the board.
    [Theory]
    [InlineData("")]
    [InlineData("Treasure")]
    [InlineData("Forest,Gruul Signet,Treasure,Phyrexian Tower")]
    public async Task ASeatThatCannotNameUnits_CastsWithAutoPay(string board)
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        await FloatTreasureAsync(game, game.Alice, ManaColor.Green);
        game.AddMana(game.Alice, "1G");
        var sources = board.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name =>
            name == "Treasure" ? (Permanent)TokenFactory.CreateTreasure(game.Alice, game.Services.Zones)
                : (Permanent)game.Place(game.Alice, name)).ToList();
        var remote = new RemoteAgent(game.Alice, _ => null);
        game.SetAgent(game.Alice, remote);

        var cast = game.CastAsync(game.Alice, bears);
        var prompt = remote.PendingPayload!.ManaPayment!;
        prompt.AutoPayAvailable.Should().BeTrue();
        prompt.AutoPayCosts.Should().BeNullOrEmpty();
        remote.Submit(new ChooseManaCommand([]) { PlayerId = game.Alice.Id });

        (await cast.WaitAsync(HangGuard.Bound)).Should().BeTrue();
        OnTheStack(game, bears).ManaSpent.Total.Should().Be(2);
        game.Alice.ManaPool.Total.Should().Be(1);
        sources.Should().OnlyContain(source => source.Zone == ZoneType.Battlefield && !source.IsTapped);
    }

    // The floating mana pays, so the prompt searches for no source to add: a filter
    // beside several Treasures took 573,215 states here.
    [Fact]
    public async Task ThePrompt_SearchesNoSources()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        for (var i = 0; i < 20; i++) game.Place(game.Alice, "Forest");
        for (var i = 0; i < 7; i++) TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        game.Place(game.Alice, "Gruul Signet");
        await FloatTreasureAsync(game, game.Alice, ManaColor.Green);
        game.AddMana(game.Alice, "GG");
        var remote = new RemoteAgent(game.Alice, _ => null);
        game.SetAgent(game.Alice, remote);

        Majik.Core.Costs.ManaPaymentResolver.ResetSearchStates();
        var cast = game.CastAsync(game.Alice, bears);
        var states = Majik.Core.Costs.ManaPaymentResolver.SearchStatesTotal;
        remote.PendingPayload!.ManaPayment!.PayableSources.Should().BeEmpty();
        remote.Submit(new ChooseManaCommand([]) { PlayerId = game.Alice.Id });

        (await cast.WaitAsync(HangGuard.Bound)).Should().BeTrue();
        states.Should().BeLessThan(100);
    }

    // CR 601.2h: a choice that pays part of the cost, or names a unit twice, is
    // refused and the same prompt stays open for a legal one.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIllegalChoice_IsAskedAgain(bool twice)
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        await FloatTreasureAsync(game, game.Alice, ManaColor.Green);
        game.AddMana(game.Alice, "1G");
        var remote = new RemoteAgent(game.Alice, _ => null);
        game.SetAgent(game.Alice, remote);

        var cast = game.CastAsync(game.Alice, bears);
        var marked = remote.PendingPayload!.ManaPayment!.Units!.Single(u => u.Treasure).Key;
        UnitAssignmentDto[] illegal = twice ? [new(marked, "{G}"), new(marked, "{1}")] : [new(marked, "{G}")];
        FluentActions.Invoking(() => remote.Submit(
            new ChooseManaCommand([], Plan: new PaymentPlanDto([], illegal)) { PlayerId = game.Alice.Id })).Should().Throw<Exception>();
        cast.IsCompleted.Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(3);

        var other = remote.PendingPayload!.ManaPayment!.Units!.First(u => !u.Treasure && u.Mana == "{C}").Key;
        remote.Submit(new ChooseManaCommand([], Plan: new PaymentPlanDto([], [new(marked, "{G}"), new(other, "{1}")]))
            { PlayerId = game.Alice.Id });
        (await cast.WaitAsync(HangGuard.Bound)).Should().BeTrue();
        OnTheStack(game, bears).ManaSpent.Treasure.Should().Be(1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task AnXSpell_CountsTheTreasureManaPaidForX(int treasures)
    {
        using var game = new TestGame();
        var hurricane = game.Place(game.Alice, "Hurricane", ZoneType.Hand);
        await FloatTreasureAsync(game, game.Alice, ManaColor.Red);
        await FloatTreasureAsync(game, game.Alice, ManaColor.Red);
        game.AddMana(game.Alice, "2G");
        game.Script(game.Alice).QueueX(2);
        game.Script(game.Alice).QueueMana(request =>
        {
            var pool = request.Context.Payer.ManaPool.Units;
            return PaymentAnswer.Of(new PaymentPlan([],
                [new(pool.Single(u => u.Color == ManaColor.Green && !u.Treasure), CostSymbol.Of(ManaColor.Green)),
                    .. pool.Where(u => u.Color != ManaColor.Green && u.Treasure == treasures > 0).Select(u => new UnitAssignment(u, CostSymbol.Generic))], []));
        });

        (await game.CastAsync(game.Alice, hurricane)).Should().BeTrue();

        OnTheStack(game, hurricane).ManaSpent.Treasure.Should().Be(treasures);
    }

    // CR 609.4b: False Dawn lets white mana pay {G}, so the white Treasure mana
    // and the green mana are two ways to pay.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ManaSpentAsAnotherColour_IsAChoiceToo(bool treasure)
    {
        using var game = new TestGame();
        var elves = game.Place(game.Alice, "Llanowar Elves", ZoneType.Hand);
        await FloatTreasureAsync(game, game.Alice, ManaColor.White);
        game.AddMana(game.Alice, "G");
        game.Services.Replacements.Register(new Majik.Core.Effects.ReplaceColoredMana(game.Alice, ManaColor.White));
        game.Script(game.Alice).QueueMana(request => PaymentAnswer.Of(new PaymentPlan([],
            [new(request.Context.Payer.ManaPool.Units.Single(u => u.Treasure == treasure),
                CostSymbol.Of(treasure ? ManaColor.White : ManaColor.Green))], [])));

        (await game.CastAsync(game.Alice, elves)).Should().BeTrue();

        game.Script(game.Alice).PaymentsAsked.Should().ContainSingle();
        OnTheStack(game, elves).ManaSpent.Treasure.Should().Be(treasure ? 1 : 0);
    }

    // CR 106.6: Treasure mana that may not be spent on this spell is no choice.
    [Fact]
    public async Task RestrictedTreasureMana_IsNoChoiceForASpellItCannotPay()
    {
        using var game = new TestGame();
        await FloatTreasureAsync(game, game.Alice, ManaColor.Red);
        var mine = game.Alice.ManaPool.Units.Single();
        var spell = ManaSpendContext.ForProspectiveCast(game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand), game.Alice);
        var plain = mine with { Treasure = false };
        var ziggurat = (Permanent)game.Place(game.Alice, "Ancient Ziggurat");
        var restricted = mine with { Restriction = ziggurat.Abilities.OfType<ManaAbility>().First().SpendRestriction };
        restricted.CanSpendOn(spell).Should().BeFalse();

        ManaUnitSelection.TreasureSpendVaries(ManaPool.Empty.Add([plain, restricted]), ManaCost.Parse("{R}"), spell).Should().BeFalse();
        ManaUnitSelection.TreasureSpendVaries(ManaPool.Empty.Add([plain, mine]), ManaCost.Parse("{R}"), spell).Should().BeTrue();
    }

    // CR 732.1, 608.2g: backing out of the choice while a cascade resolves casts
    // nothing, spends nothing and the game goes on.
    [Fact]
    public async Task CancellingATaxedCascadeCast_CastsNothing()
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
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);

        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Library);
        game.Alice.ManaPool.Total.Should().Be(2);
    }
}
