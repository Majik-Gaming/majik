using System.Text.Json;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Proves the independent single-green activation and the conditional printed output in games.
/// </summary>
[Trait("Category", "Guard")]
[PlaysFamily(FerociousManaFamily.FamilyName)]
public sealed class FerociousManaInAGameTests(ITestOutputHelper output)
{
    private const string Whisperer = "Whisperer of the Wilds";
    private const string Fanatic = "Fanatic of Rhonas";
    private static FerociousManaFamily Family => FamilyRegistry.Reader<FerociousManaFamily>();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => new CardLineGame((name, lines) =>
        OnlyLiveControlledCreaturePowerEnablesThePrintedActivation(name, Assert.Single(lines).Parameters));

    private static bool Plays(CardEntity card, PrintedLine _) =>
        EmbeddedCardRepository.HasFactory(card.Name) || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static TheoryData<string> Cards => Family.Cards();

    [Fact]
    [Validates(Whisperer, 1)]
    public async Task BothCardsHaveAnIndependentSingleGreenActivation()
    {
        foreach (var name in new[] { Whisperer, Fanatic })
        {
            using var game = new TestGame();
            game.SetTurn(game.Alice, turn: 2);
            var source = (Permanent)game.Place(game.Alice, name);
            source.ClearSummoningSickness();
            var enabled = source.Abilities.OfType<ManaAbility>().Where(ability => ability.CanActivate()).ToArray();
            Assert.Single(enabled).ManaGenerated.Should().Be(ManaCost.Parse("G"));

            await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, enabled[0]));

            source.IsTapped.Should().BeTrue();
            game.Alice.ManaPool.CanPay(ManaCost.Parse("G")).Should().BeTrue();
            game.Alice.ManaPool.CanPay(ManaCost.Parse("GG")).Should().BeFalse();
        }
    }

    [Fact]
    public async Task WhispererCastsAsAZeropowerTwoToughnessHumanShaman()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, turn: 2);
        var card = game.Place(game.Alice, Whisperer, ZoneType.Hand);
        game.AddMana(game.Alice, "GG");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        card.HasType(CardType.Creature).Should().BeTrue();
        card.Subtypes.Should().BeEquivalentTo([CardSubtype.Human, CardSubtype.Shaman]);
        var creature = Assert.IsAssignableFrom<Permanent>(card);
        creature.GetEffectivePower().Should().Be(0);
        creature.GetEffectiveToughness().Should().Be(2);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task IndependentLandsStayCompactBesideFerocious()
    {
        // Start small so an order-search regression fails before the larger boards.
        foreach (var (lands, ferocious, mixed) in new[]
                 { (8, false, false), (14, true, false), (20, false, false),
                     (20, true, false), (12, false, true), (12, true, true) })
            await AssertBoundedPayment(lands, ferocious, mixed);
    }

    [Theory]
    [InlineData("Treasure")]
    [InlineData("Karplusan Forest")]
    [InlineData("Talisman of Impulse")]
    [InlineData("Phyrexian Altar")]
    [InlineData("Springleaf Drum")]
    public async Task IndependentLandsStayCompactBesideACostedSource(string extra)
    {
        // Run the smallest board first so a regression fails before the large search.
        foreach (var lands in new[] { 8, 14, 20 })
        foreach (var ferocious in new[] { false, true })
            await AssertBoundedPayment(lands, ferocious, mixed: false, extra);
    }

    [Theory]
    [InlineData("Paradise Druid", 0)]
    [InlineData("Dungrove Elder", 0)]
    [InlineData(null, 7)]
    [InlineData("Karplusan Forest", 5)]
    public async Task PowerReadsStayCompactBesideStockCreaturesAndSeveralTreasures(string? extra, int treasures)
    {
        foreach (var lands in new[] { 8, 12, 20 })
        foreach (var ferocious in new[] { false, true })
            await AssertBoundedPayment(lands, ferocious, mixed: false, extra, treasures);
    }

    [Theory]
    [InlineData("Gruul Signet", null, false)]
    [InlineData("Fire-Lit Thicket", null, false)]
    [InlineData("Wastewood Verge", null, false)]
    [InlineData("Gruul Signet", "Karplusan Forest", false)]
    [InlineData(null, "Knight of the Reliquary", false)]
    [InlineData(null, "Knight of the Reliquary", true)]
    [InlineData("Urza's Tower", null, false)]
    [InlineData("Star Compass", null, false)]
    [InlineData("Reflecting Pool", null, false)]
    public async Task StableFerociousStaysCompactWithFilteredManaAndSeveralSacrifices(
        string? extra, string? writer, bool opponent)
    {
        foreach (var lands in new[] { 8, 12, 20 })
        foreach (var treasures in new[] { 3, 5, 7 })
            await AssertBoundedPayment(lands, ferocious: true, mixed: false, extra, treasures, writer,
                opponent, commander: true);
    }

    [Theory]
    [InlineData("Chromatic Star", null, false)]
    [InlineData("Springleaf Drum", null, false)]
    [InlineData("Holdout Settlement", null, false)]
    [InlineData("Wall of Roots", null, false)]
    [InlineData("Overabundance", null, false)]
    [InlineData(null, "Sterling Grove", false)]
    [InlineData(null, "Sterling Grove", true)]
    [InlineData(null, "Ghitu Lavarunner", false)]
    [InlineData(null, "Ghitu Lavarunner", true)]
    public async Task StableFerociousStaysCompactBesideOtherOrdinaryCostsAndLegacyWrites(
        string? extra, string? writer, bool opponent)
    {
        foreach (var treasures in new[] { 3, 5, 7 })
            await AssertBoundedPayment(8, ferocious: true, mixed: false, extra, treasures, writer,
                opponent, commander: true);
    }

    [Theory]
    [InlineData("Gruul Signet")]
    [InlineData("Fire-Lit Thicket")]
    public async Task SeveralFiltersShareTheSameFiniteSupplyOfSacrifices(string filter)
    {
        foreach (var (copies, treasures) in new[] { (2, 3), (3, 5), (4, 7) })
            await AssertBoundedPayment(8, ferocious: true, mixed: false, filter, treasures,
                commander: true, copies: copies);
    }

    [Theory]
    [InlineData("Paradise Druid", "Garruk's Uprising", false, 0)]
    [InlineData("Paradise Druid", "Swiftfoot Boots", false, 0)]
    [InlineData("Paradise Druid", "Tangleweave Armor", false, 0)]
    [InlineData("Paradise Druid", "Regal Imperiosaur", false, 0)]
    [InlineData("Paradise Druid", "Surrak and Goreclaw", false, 0)]
    [InlineData("Paradise Druid", "Garruk's Uprising", true, 0)]
    [InlineData("Paradise Druid", "Swiftfoot Boots", true, 0)]
    [InlineData("Paradise Druid", "Tangleweave Armor", true, 0)]
    [InlineData("Paradise Druid", "Regal Imperiosaur", true, 0)]
    [InlineData("Paradise Druid", "Surrak and Goreclaw", true, 0)]
    [InlineData("Dungrove Elder", "Garruk's Uprising", false, 0)]
    [InlineData(null, "Swiftfoot Boots", false, 5)]
    [InlineData(null, "Swiftfoot Boots", false, 7)]
    [InlineData(null, "Regal Imperiosaur", false, 5)]
    [InlineData("Dungrove Elder", "Kenrith's Transformation", false, 5)]
    [InlineData("Paradise Druid", "Springleaf Drum", false, 0)]
    public async Task StableLayerEffectsKeepTheStockPowerReadCompact(string? extra, string writer, bool opponent, int treasures)
    {
        var ferocious = extra == "Dungrove Elder"
            || !opponent && writer is "Tangleweave Armor" or "Regal Imperiosaur" or "Surrak and Goreclaw";
        foreach (var lands in new[] { 8, 12, 20 })
            await AssertBoundedPayment(lands, ferocious, mixed: false, extra, treasures, writer, opponent);
    }

    [Theory]
    [InlineData("Klothys, God of Destiny", false)]
    [InlineData("Klothys, God of Destiny", true)]
    [InlineData("Heliod, Sun-Crowned", false)]
    [InlineData("Heliod, Sun-Crowned", true)]
    [InlineData("Bello, Bard of the Brambles", false)]
    [InlineData("Bello, Bard of the Brambles", true)]
    [InlineData("Serra Ascendant", true)]
    public async Task IrrelevantDeparturesKeepPowerReadsCompact(string writer, bool opponent)
    {
        foreach (var lands in new[] { 8, 12, 20 })
        foreach (var treasures in new[] { 1, 3 })
            await AssertBoundedPayment(lands, ferocious: false, mixed: false, treasures: treasures,
                writer: writer, opponent: opponent, commander: true);
    }

    [Theory]
    [InlineData("Garruk's Uprising", false)]
    [InlineData("Garruk's Uprising", true)]
    [InlineData("Paradise Druid", false)]
    [InlineData("Paradise Druid", true)]
    public async Task KeywordGrantsToOtherObjectsKeepSubtypeReadsCompact(string writer, bool opponent)
    {
        foreach (var lands in new[] { 8, 12, 20 })
        foreach (var treasures in new[] { 5, 6, 7 })
            await AssertBoundedPayment(lands, ferocious: true, mixed: false, "Regal Imperiosaur", treasures,
                writer, opponent, commander: true);
    }

    private async Task AssertBoundedPayment(int lands, bool ferocious, bool mixed, string? extra = null,
        int treasures = 0, string? writer = null, bool opponent = false, bool commander = false, int copies = 1)
    {
        var seat = new TestSeat(Commanders: ["Ghalta, Primal Hunger"]);
        using var game = commander || writer == "Tangleweave Armor"
            ? new TestGame(seat, seat, carol: seat, dave: seat, format: GameFormat.Commander, playersGame: true)
            : new TestGame(carol: new(), dave: new(), playersGame: true);
        game.SetTurn(game.Alice, turn: 6);
        var source = (Permanent)game.Place(game.Alice, Whisperer);
        source.ClearSummoningSickness();
        var witness = (Permanent)game.Place(game.Alice,
            ferocious && writer is null or "Knight of the Reliquary" or "Karplusan Forest" or "Sterling Grove"
                or "Ghitu Lavarunner" ? "Shivan Dragon" : "Hill Giant");
        for (var i = 0; i < lands; i++)
        {
            if (mixed)
            {
                var land = new Land($"Land {i}") { Owner = game.Alice, Controller = game.Alice };
                land.AddAbility(new ManaAbility(land, game.Alice, ManaCost.Parse(i % 2 == 0 ? "G" : "U")));
                game.Place(game.Alice, land);
            }
            else game.Place(game.Alice, "Forest");
        }

        if (extra == "Treasure") TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        else if (extra is not null)
        {
            for (var i = 0; i < copies; i++)
            {
                var permanent = (Permanent)game.Place(game.Alice, extra);
                if (extra == "Paradise Druid") permanent.ClearSummoningSickness();
            }
        }
        for (var i = 0; i < treasures; i++)
            TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        if (treasures > 0 && extra == "Karplusan Forest")
            game.Place(game.Alice, "Talisman of Impulse");

        if (writer is not null)
        {
            var permanent = (Permanent)game.Place(opponent ? game.Bob : game.Alice, writer);
            if (permanent.GetEffectiveSubtypes().Contains(CardSubtype.Equipment)
                || permanent.GetEffectiveSubtypes().Contains(CardSubtype.Aura))
                permanent.AttachTo(opponent ? (Permanent)game.Place(game.Bob, "Hill Giant") : witness);
        }

        var extraMana = extra switch
        {
            "Phyrexian Altar" => 2,
            "Karplusan Forest" when treasures > 0 => 2,
            "Overabundance" => lands,
            null or "Dungrove Elder" or "Regal Imperiosaur" or "Chromatic Star" => 0,
            _ => 1,
        };
        var writerMana = writer is "Springleaf Drum" or "Karplusan Forest" || writer == "Paradise Druid" && !opponent ? 1 : 0;
        var maximum = lands + (ferocious || extra == "Dungrove Elder" ? 2 : 1) + extraMana * copies + treasures + writerMana;
        var context = PaymentContext.For(game.Alice);
        foreach (var amount in new[] { maximum, maximum + 1 })
        {
            var cost = TotalCost.OfMana(ManaCost.Parse($"{{{amount - 1}}}G"), ManaSpendContext.None);
            ManaPaymentResolver.ResetSearchStates();
            Assert.Equal(amount == maximum, Payment.IsPayable(cost, context));
            var states = ManaPaymentResolver.SearchStatesTotal;
            if (writer is not null) output.WriteLine($"{lands} Forests, cost {amount}, {states} states");
            Assert.True(states <= 32 * lands, $"Visited {states} states on {lands} lands for {amount} mana.");
        }

        var hurricane = game.Place(game.Alice, "Hurricane", ZoneType.Hand);
        var remote = new RemoteAgent(game.Alice, id => id == hurricane.InstanceId ? hurricane : null);
        ManaPaymentResolver.ResetSearchStates();
        var pending = remote.ChooseXAsync(game.Context(game.Alice), hurricane);
        var maxX = remote.PendingPayload?.MaxX;
        var hintStates = ManaPaymentResolver.SearchStatesTotal;
        remote.Submit(new ChooseXCommand(0) { PlayerId = game.Alice.Id });
        Assert.Equal(0, await pending.WaitAsync(HangGuard.Bound));
        Assert.Equal(maximum - 1, maxX);
        if (writer is not null) output.WriteLine($"{lands} Forests, X hint {maxX}, {hintStates} states");
        Assert.True(hintStates <= 64 * lands, $"Visited {hintStates} states for the X hint on {lands} lands.");
    }

    // CR 601.2g, 605.3a, 613. The read changes with the tokens that have left
    // or with what the Tower takes, so equal Treasures are counted, not listed.
    [Theory]
    [InlineData("Shivan Dragon", Whisperer, null, 4)]
    [InlineData("Shivan Dragon", "Elvish Mystic", null, 3)]
    [InlineData("Hill Giant", Whisperer, null, 3)]
    [InlineData("Glitters", Whisperer, null, 2)]
    [InlineData("Glitters", "Elvish Mystic", null, 1)]
    [InlineData("Glitters on Shivan Dragon", Whisperer, null, 2)]
    [InlineData("Glitters", Whisperer, "Springleaf Drum", 3)]
    [InlineData("Glitters", Whisperer, "Karplusan Forest", 3)]
    [InlineData("Glitters", Whisperer, "Gruul Signet", 3)]
    [InlineData("Glitters", Whisperer, "Chromatic Star", 2)]
    [InlineData("Shivan Dragon", Whisperer, "Gruul Signet", 5)]
    [InlineData("Shivan Dragon", Whisperer, "Springleaf Drum", 5)]
    public async Task EqualTreasuresAreCountedWhileTheBoardChanges(string witness, string creature, string? extra, int beyond)
    {
        foreach (var lands in new[] { 8, 12, 20 })
        {
            // Beside the Tower, a second outlet or a Giant that never has the power leaves more to rule out.
            var bound = (witness == "Hill Giant" || witness == "Shivan Dragon" && extra == "Springleaf Drum" ? 128 : 64) * lands;
            var fewest = 0L;
            foreach (var treasures in new[] { 3, 5, 7 })
            {
                using var game = ChangingBoard(witness, creature, extra, lands, treasures, out _);
                var maximum = lands + treasures + beyond;
                long states = 0;
                foreach (var amount in new[] { maximum, maximum + 1 })
                {
                    var cost = TotalCost.OfMana(ManaCost.Parse($"{{{amount - 1}}}G"), ManaSpendContext.None);
                    ManaPaymentResolver.ResetSearchStates();
                    Assert.Equal(amount == maximum, Payment.IsPayable(cost, PaymentContext.For(game.Alice)));
                    states = Math.Max(states, ManaPaymentResolver.SearchStatesTotal);
                    Assert.True(states <= bound, $"Visited {states} states on {lands} lands for {amount} mana.");
                }

                var hurricane = game.Place(game.Alice, "Hurricane", ZoneType.Hand);
                var remote = new RemoteAgent(game.Alice, id => id == hurricane.InstanceId ? hurricane : null);
                ManaPaymentResolver.ResetSearchStates();
                var pending = remote.ChooseXAsync(game.Context(game.Alice), hurricane);
                var maxX = remote.PendingPayload?.MaxX;
                var hint = ManaPaymentResolver.SearchStatesTotal;
                remote.Submit(new ChooseXCommand(0) { PlayerId = game.Alice.Id });
                await pending.WaitAsync(HangGuard.Bound);
                Assert.Equal(maximum - 1, maxX);
                Assert.True(hint <= bound, $"Visited {hint} states for the X hint on {lands} lands.");
                output.WriteLine($"{lands} Forests, {treasures} Treasures: {states} states, X hint {hint}");
                if (treasures == 3) fewest = states;
                Assert.True(states <= 5 * fewest, $"{fewest} states with 3 Treasures became {states} with {treasures}.");
            }
        }
    }

    // CR 106.6, 601.2g. Naming every source is one question about all of them.
    [Theory]
    [InlineData("Shivan Dragon", null, 2)]
    [InlineData("Shivan Dragon", "Gruul Signet", 3)]
    [InlineData("Glitters", null, 2)]
    [InlineData("Glitters", "Gruul Signet", 3)]
    public async Task NamingEverySourceCountsEqualTreasures(string witness, string? extra, int beyond)
    {
        foreach (var treasures in new[] { 3, 5, 7 })
        {
            const int lands = 8;
            using var game = ChangingBoard(witness, Whisperer, extra, lands, treasures, out var sources);
            var payer = game.Alice;
            var total = lands + treasures + beyond;
            if (witness == "Shivan Dragon")
            {
                // The player answers the Tower's sacrifice separately, so only the question is asked with it.
                var all = TestPayments.Request(payer, $"{total + 1}G");
                ManaPaymentResolver.ResetSearchStates();
                Assert.NotNull(all.PlanFrom(sources));
                var asked = ManaPaymentResolver.SearchStatesTotal;
                output.WriteLine($"Tower {extra}: {treasures} Treasures named, {asked} states");
                Assert.InRange(asked, 1, 128 * lands);
            }
            var named = sources.Where(source => source.Name != "Phyrexian Tower").ToList();
            var spell = game.Place(payer, "Hurricane", ZoneType.Hand);
            var request = TestPayments.Request(payer, $"{total - 1}G", spell);
            ManaPaymentResolver.ResetSearchStates();
            Assert.NotNull(request.PlanFrom(named));
            var states = ManaPaymentResolver.SearchStatesTotal;
            output.WriteLine($"{witness} {extra}: {treasures} Treasures named, {states} states");
            Assert.True(states <= 128 * lands, $"Visited {states} states for {named.Count} named sources.");
            var remote = new RemoteAgent(payer, id => named.Find(source => source.InstanceId == id));
            var pending = remote.ChoosePaymentAsync(game.Context(payer), request);
            remote.Submit(new ChooseManaCommand(named.Select(source => source.InstanceId).ToArray()) { PlayerId = payer.Id });
            var answer = await pending.WaitAsync(HangGuard.Bound);
            request.Check(answer).Should().BeNull();
            var plan = Assert.IsType<PaymentPlan>(answer.Plan);
            Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context(payer))).Paid);
            Assert.All(named.OfType<Permanent>().Where(source => source.IsToken),
                token => Assert.NotEqual(ZoneType.Battlefield, token.Zone));
        }
    }

    // CR 601.2g, 605.3a. The Tower takes the only creature with the power, so it goes after the read.
    [Fact]
    public async Task TheTowerTakesTheOnlyWitnessAfterItIsRead()
    {
        using var game = ChangingBoard("Shivan Dragon", Whisperer, extra: null, lands: 0, treasures: 3, out var sources);
        var dragon = game.Alice.Zones.Battlefield.GetCards().Cast<Card>().Single(card => card.Name == "Shivan Dragon");
        var request = TestPayments.Request(game.Alice, "3BBGG");
        var found = Assert.IsType<PaymentPlan>(request.PlanFrom(sources));
        var tower = found.Activations.Single(use => use.Source == sources[0].Ref) with { CostObjects = [dragon] };
        var rest = found.Activations.Where(use => use.Source != tower.Source).ToArray();
        var early = request.PlanWith([tower, .. rest]);
        Assert.NotNull(request.Check(PaymentAnswer.Of(early)));
        Assert.False((await Payment.ExecuteAsync(request.Cost, early, request.Context, game.Context())).Paid);
        Assert.All(sources.Append(dragon), card => Assert.Equal(ZoneType.Battlefield, card.Zone));

        var late = request.PlanWith([.. rest, tower]);
        Assert.Null(request.Check(PaymentAnswer.Of(late)));
        Assert.True((await Payment.ExecuteAsync(request.Cost, late, request.Context, game.Context())).Paid);
        Assert.Equal(ZoneType.Graveyard, dragon.Zone);
    }

    private static TestGame ChangingBoard(string witness, string creature, string? extra, int lands, int treasures,
        out List<Card> sources)
    {
        var game = new TestGame(carol: new(), dave: new(), playersGame: true);
        var payer = game.Alice;
        game.SetTurn(payer, turn: 6);
        sources = [];
        if (witness.StartsWith("Glitters", StringComparison.Ordinal))
        {
            var bearer = (Permanent)game.Place(payer, witness == "Glitters" ? "Grizzly Bears" : "Shivan Dragon");
            ((Permanent)game.Place(payer, "All That Glitters")).AttachTo(bearer);
        }
        else
        {
            game.Place(payer, witness);
            sources.Add(game.Place(payer, "Phyrexian Tower"));
        }
        sources.Add(game.Place(payer, creature));
        ((Permanent)sources[^1]).ClearSummoningSickness();
        for (var i = 0; i < lands; i++) sources.Add(game.Place(payer, "Forest"));
        if (extra is not null) sources.Add(game.Place(payer, extra));
        for (var i = 0; i < treasures; i++) sources.Add(TokenFactory.CreateTreasure(payer, game.Services.Zones));
        return game;
    }

    [Theory]
    [InlineData("Oakenform", false)]
    [InlineData("Oakenform", true)]
    [InlineData("Regal Imperiosaur", false)]
    [InlineData("Regal Imperiosaur", true)]
    [InlineData("Serra Ascendant", false)]
    [InlineData("Serra Ascendant", true)]
    public async Task RemoteNamedPaymentUsesContinuousPowerBesideAConditionalWardGrant(string modifier, bool treasure)
    {
        var seat = new TestSeat(Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(seat, seat, carol: seat, dave: seat, format: GameFormat.Commander, playersGame: true);
        var payer = game.Alice;
        game.SetTurn(payer, turn: 6);
        var source = (Permanent)game.Place(payer, Whisperer);
        source.ClearSummoningSickness();
        var witness = (Permanent)game.Place(payer, "Hill Giant");
        var effect = (Permanent)game.Place(payer, modifier);
        if (modifier == "Oakenform") effect.AttachTo(witness);
        game.Place(payer, "Innkeeper's Talent");
        var feeder = treasure ? TokenFactory.CreateTreasure(payer, game.Services.Zones) : game.Place(payer, "Forest");
        var spell = game.Place(payer, "Trained Armodon", ZoneType.Hand);
        var request = TestPayments.Request(payer, "1GG", spell);
        var remote = new RemoteAgent(payer, id => id == source.InstanceId ? source : id == feeder.InstanceId ? feeder : null);
        var pending = remote.ChoosePaymentAsync(game.Context(payer), request);
        remote.Submit(new ChooseManaCommand([feeder.InstanceId, source.InstanceId]) { PlayerId = payer.Id });
        var answer = await pending.WaitAsync(HangGuard.Bound);
        request.Check(answer).Should().BeNull();
        var plan = Assert.IsType<PaymentPlan>(answer.Plan);
        plan.Assignments.Select(assign => assign.Unit.Source).Should().BeEquivalentTo([feeder.Ref, source.Ref, source.Ref]);
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context(payer))).Paid);
        Assert.True(source.IsTapped);
        Assert.Equal(treasure, feeder.Zone != ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("Gruul Signet")]
    [InlineData("Fire-Lit Thicket")]
    public async Task GroupedFeederSupplyAgreesWithOrderedSearchAndPaysWithTheSelectedUnits(string filterName)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var source = (Permanent)game.Place(payer, Whisperer);
        source.ClearSummoningSickness();
        game.Place(payer, "Shivan Dragon");
        var filter = game.Place(payer, filterName);
        var forest = game.Place(payer, "Forest");
        var tokens = Enumerable.Range(0, 3).Select(_ => TokenFactory.CreateTreasure(payer, game.Services.Zones)).ToArray();
        var request = TestPayments.Request(payer, "GGRR");
        var options = new ICard[] { source, filter, forest }.Concat(tokens).Select(card =>
            (IReadOnlyList<IManaAbility>)Payment.AbilitiesOf(card, game.Services.Effects)
                .Where(ability => ManaPaymentResolver.CouldActivateInSequence(ability, payer))
                .SelectMany(ability => ProjectedManaAbility.For(ability, null, includeFeeders: true)).ToArray()).ToArray();
        List<IManaAbility>? ordered;
        using (ManaPaymentResolver.WithoutPlainPhase())
        using (ManaPaymentResolver.WithoutGrouping())
            ordered = ManaPaymentResolver.FindOrderedPayment(payer.ManaPool, options, request.Mana, null,
                everySource: false, required: -1, manual: false, keepLastLife: false, reservedLife: 0);
        var compact = ManaPaymentResolver.FindPayment(payer.ManaPool, options, request.Mana, null, everySource: false);
        Assert.NotNull(ordered);
        Assert.NotNull(compact);
        Assert.Equal(ordered.Count, compact.Count);

        var named = Assert.IsType<PaymentPlan>(request.PlanFrom([filter, tokens[1], source]));
        var funding = Assert.Single(named.Activations.Single(activation => activation.Source == filter.Ref).ActivationPayment!);
        Assert.Contains(funding.Source, new[] { tokens[1].Ref, source.Ref });
        Assert.True((await Payment.ExecuteAsync(request.Cost, named, request.Context, game.Context())).Paid);
        Assert.DoesNotContain(tokens[1], payer.Zones.Battlefield.CardsView);
        Assert.Contains(tokens[0], payer.Zones.Battlefield.CardsView);
        Assert.Contains(tokens[2], payer.Zones.Battlefield.CardsView);
        Assert.True(filter is Permanent { IsTapped: true });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealArtifactAndLifeThresholdsKeepTheWitnessBeforeItsLoss(bool lifeThreshold)
    {
        var seat = new TestSeat(Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(seat, seat, carol: seat, dave: seat, format: GameFormat.Commander, playersGame: true);
        var payer = game.Alice;
        game.SetTurn(payer, turn: 6);
        var source = (Permanent)game.Place(payer, Whisperer);
        source.ClearSummoningSickness();
        Card feeder;
        if (lifeThreshold)
        {
            payer.LoseLife(10);
            game.Place(payer, "Serra Ascendant");
            game.Place(game.Bob, "Overabundance");
            feeder = game.Place(payer, "Forest");
        }
        else
        {
            var witness = (Permanent)game.Place(payer, "Grizzly Bears");
            ((Permanent)game.Place(payer, "All That Glitters")).AttachTo(witness);
            feeder = TokenFactory.CreateTreasure(payer, game.Services.Zones);
        }

        var request = TestPayments.Request(payer, lifeThreshold ? "2GG" : "1GG");
        var plan = Assert.IsType<PaymentPlan>(request.PlanFrom([feeder, source]));
        Assert.Equal([source.Ref, feeder.Ref], plan.Activations.Select(activation => activation.Source));
        var reversed = request.PlanWith(plan.Activations.Reverse().ToArray());
        Assert.NotNull(request.Check(PaymentAnswer.Of(reversed)));
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
    }

    [Theory]
    [InlineData("Klothys, God of Destiny", "{R/G}", true)]
    [InlineData("Klothys, God of Destiny", "{W}", false)]
    [InlineData("Bello, Bard of the Brambles", "{4}", true)]
    [InlineData("Bello, Bard of the Brambles", "{3}", false)]
    public async Task DeparturesThatChangeDevotionOrRemoveAnAnimatedWitnessRetainTheirOrder(
        string writer, string manaCost, bool ferocious)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        game.SetTurn(payer, turn: 6);
        var whisperer = (Permanent)game.Place(payer, Whisperer);
        whisperer.ClearSummoningSickness();
        var effectSource = (Permanent)game.Place(payer, writer);
        game.Place(payer, "Hill Giant");
        game.Place(payer, "Grizzly Bears");
        game.Place(payer, "Grizzly Bears");
        var departing = game.Place(payer, new Artifact("Sacrificable mana source", manaCost));
        departing.AddAbility(new ManaAbility(departing, payer, ManaCost.Parse("U"), canActivateCheck: null,
            additionalCostPayer: _ => ManaAbilityCosts.SacrificeSource(departing))
        {
            CostSacrificesOrDiscards = true,
            CostSacrificesOnlyItsSource = true,
        });
        // Klothys starts at six devotion apart from the artifact (CR 700.5).
        // Bello grants haste to the animated artifact, which just entered (CR 302.6, 702.10).
        var witness = writer == "Klothys, God of Destiny" ? effectSource : departing;
        Assert.Equal(ferocious, CurrentCharacteristics.HasType(witness, CardType.Creature));
        Assert.Equal(!ferocious, PaymentCharacteristicStability.IsFixed(payer, CharacteristicSet.Types,
            PaymentReadInputs.Tapped | PaymentReadInputs.UnspentMana, departures: new HashSet<ICard> { departing }));

        var request = TestPayments.Request(payer, "UGG");
        var plan = request.PlanFrom([departing, whisperer]);
        if (!ferocious)
        {
            Assert.NotNull(request.Check(PaymentAnswer.Of(plan)));
            return;
        }

        var expectedOrder = new[] { whisperer.Ref, departing.Ref };
        Assert.Equal(expectedOrder, plan.Activations.Select(use => use.Source));
        var reversed = request.PlanWith(plan.Activations.Reverse().ToArray());
        Assert.NotNull(request.Check(PaymentAnswer.Of(reversed)));
        var payload = BotDecisionCodec.EncodePayment(PaymentAnswer.Of(plan), request);
        var replay = JsonSerializer.Deserialize<BotDecisionPayload>(JsonSerializer.Serialize(payload))!;
        var context = game.Context(payer);
        var decoded = BotDecisionCodec.DecodePayment(replay, context, request);
        Assert.Null(request.Check(decoded));
        var replayed = Assert.IsType<PaymentPlan>(decoded.Plan);
        Assert.Equal(expectedOrder, replayed.Activations.Select(use => use.Source));
        replayed.Assignments.Select(assignment => assignment.Unit.Source)
            .Should().BeEquivalentTo([departing.Ref, whisperer.Ref, whisperer.Ref]);
        Assert.True((await Payment.ExecuteAsync(request.Cost, replayed, request.Context, context)).Paid);
        Assert.Equal(ZoneType.Graveyard, departing.Zone);
        Assert.False(CurrentCharacteristics.HasType(witness, CardType.Creature));
    }

    [Fact]
    public void AColoredDepartureOnlyContributesToItsControllersDevotion()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Klothys, God of Destiny");
        var payerArtifact = game.Place(game.Alice, new Artifact("Payer's hybrid permanent", "{R/G}"));
        var otherArtifact = game.Place(game.Bob, new Artifact("Opponent's hybrid permanent", "{R/G}"));
        bool KeepsTypes(ICard departing) => PaymentCharacteristicStability.IsFixed(game.Alice, CharacteristicSet.Types,
            PaymentReadInputs.None, departures: new HashSet<ICard> { departing });

        Assert.True(KeepsTypes(payerArtifact));
        Assert.False(KeepsTypes(otherArtifact));
    }

    [Fact]
    public async Task TreasureThatReceivesAKeywordGrantStillEnablesFerocious()
    {
        using var game = new TestGame();
        var payer = game.Alice;
        game.SetTurn(payer, turn: 2);
        var whisperer = (Permanent)game.Place(payer, Whisperer);
        whisperer.ClearSummoningSickness();
        var witness = (Permanent)game.Place(payer, "Hill Giant");
        var treasure = TokenFactory.CreateTreasure(payer, game.Services.Zones);
        var grantsFlying = ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Artifact) & ObjectFilter.YouControl),
            new LayerPart.Abilities(AbilityChange.AddKeywords("Flying")));
        game.Services.Effects.Register(new DefinedStaticEffect(grantsFlying, Layer.Abilities, witness));
        var condition = ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Treasure) & ObjectFilter.HasKeyword("Flying"));
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(Selector.SourceMatching(condition),
            new LayerPart.PtModify(PtFormula.Of(1, 0))), Layer.PT_Modify, witness));
        Assert.Equal(4, witness.GetEffectivePower());

        var request = TestPayments.Request(payer, "UGG");
        var plan = Assert.IsType<PaymentPlan>(request.PlanFrom([treasure, whisperer]));
        Assert.Equal([whisperer.Ref, treasure.Ref], plan.Activations.Select(use => use.Source));
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
        Assert.Equal(3, witness.GetEffectivePower());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpposingPowerIsStillRelevantWhenAnEffectReadsIt(bool projected)
    {
        using var game = new TestGame();
        if (projected)
            game.Place(game.Bob, "Serra Ascendant");
        else
        {
            var opaque = game.Place(game.Bob, new Creature("Opaque opposing power", "{1}", 1, 1));
            opaque.DefinePowerToughnessModifier(PowerToughnessModifier.Each(static _ => 5));
        }
        var witness = (Permanent)game.Place(game.Alice, "Hill Giant");
        var inputs = PaymentReadInputs.Tapped | PaymentReadInputs.UnspentMana;
        var reads = CharacteristicSet.Types | PaymentCharacteristicStability.PowerAndToughness;
        Assert.True(PaymentCharacteristicStability.IsFixed(game.Alice, reads, inputs, payerPowerOnly: true));
        var greatest = Quantity.GreatestPower(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & !ObjectFilter.YouControl));
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Source, new LayerPart.PtModify(new PtFormula(greatest, null))),
            Layer.PT_Modify, witness));
        // The declared life threshold is stable across taps and mana changes (CR 613.8).
        Assert.Equal(projected, PaymentCharacteristicStability.IsFixed(game.Alice, reads, inputs, payerPowerOnly: true));
        if (projected)
        {
            Assert.False(PaymentCharacteristicStability.IsFixed(game.Alice, reads, inputs | PaymentReadInputs.Life, payerPowerOnly: true));
            Assert.Equal(4, witness.GetEffectivePower());
            game.Bob.SetLifeTotal(30);
            Assert.Equal(9, witness.GetEffectivePower());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeywordDependenciesAgreeWithOrderedAndLiveFunding(bool readsTheChangingGrant)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        game.SetTurn(payer, turn: 2);
        var druid = (Permanent)game.Place(payer, "Paradise Druid");
        var whisperer = (Permanent)game.Place(payer, Whisperer);
        druid.ClearSummoningSickness();
        whisperer.ClearSummoningSickness();
        var witness = (Permanent)game.Place(payer, "Hill Giant");
        var forest = game.Place(payer, "Forest");

        // CR 613.1f-g. A tap removes the Druid's hexproof, which removes the
        // witness's flying, which removes the power that pays for Ferocious.
        var hasHexproofDruid = ObjectFilter.OnTheBattlefield(ObjectFilter.Named(druid.Name) & ObjectFilter.HasKeyword("Hexproof"));
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.SourceMatching(hasHexproofDruid), new LayerPart.Abilities(AbilityChange.AddKeywords("Flying"))),
            Layer.Abilities, witness));
        var boosted = readsTheChangingGrant ? Selector.SourceMatching(ObjectFilter.HasKeyword("Flying")) : Selector.Source;
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(boosted, new LayerPart.PtModify(PtFormula.Of(1, 0))), Layer.PT_Modify, witness));

        var request = TestPayments.Request(payer, "WGGG");
        var named = new[] { druid, whisperer, forest };
        var plan = Assert.IsType<PaymentPlan>(request.PlanFrom(named));
        var options = named.Select(card => (IReadOnlyList<IManaAbility>)Payment.AbilitiesOf(card, game.Services.Effects)
            .Where(ability => ManaPaymentResolver.CouldActivateInSequence(ability, payer))
            .SelectMany(ability => ProjectedManaAbility.For(ability, null, includeFeeders: true, demand: 4))
            .ToArray()).ToArray();
        using (ManaPaymentResolver.WithoutGrouping())
        using (ManaPaymentResolver.WithoutPlainPhase())
        {
            List<IManaAbility>? Ordered(ManaCost cost) => ManaPaymentResolver.FindOrderedPayment(
                payer.ManaPool, options, cost, null, everySource: true, required: -1, manual: false,
                keepLastLife: false, reservedLife: 0);
            var ordered = Assert.IsType<List<IManaAbility>>(Ordered(request.Mana));
            Assert.True(ordered.Select(ability => (ICard)ability.Source).ToHashSet().SetEquals(named));
            Assert.Null(Ordered(ManaCost.Parse("WGGGG")));
        }
        var activations = plan.Activations.Select(activation => activation.Source).ToList();
        if (readsTheChangingGrant)
            Assert.True(activations.IndexOf(whisperer.Ref) < activations.IndexOf(druid.Ref));
        Assert.Equal(2, plan.Assignments.Count(assignment => assignment.Unit.Source == whisperer.Ref));
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
        Assert.Equal(readsTheChangingGrant ? 3 : 4, witness.GetEffectivePower());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamedTreasurePaymentsKeepTheirFundingAndRespectAPowerCount(bool countTreasures)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var source = (Permanent)game.Place(payer, Whisperer);
        source.ClearSummoningSickness();
        var witness = countTreasures
            ? game.Place(payer, DefinitionBuild.Build(
                CardDefinition.CreatureWithTwoStars("Artifact count fixture", "{G}")
                    .WithAbility(new ControlledSubtypePowerToughnessDef(CardType.Artifact, CardSubtype.Treasure)), payer))
            : game.Place(payer, "Shivan Dragon");
        var treasures = Enumerable.Range(0, 4)
            .Select(_ => TokenFactory.CreateTreasure(payer, game.Services.Zones)).ToArray();
        Assert.Equal(countTreasures ? 4 : 5, ((Permanent)witness).GetEffectivePower());

        var request = TestPayments.Request(payer, "UGG");
        var treasure = treasures[0];
        var plan = Assert.IsType<PaymentPlan>(request.PlanFrom([treasure, source]));
        if (countTreasures)
            Assert.Equal([source.Ref, treasure.Ref], plan.Activations.Select(use => use.Source));
        Assert.Equal([source.Ref, source.Ref, treasure.Ref], plan.Assignments.Select(assign => assign.Unit.Source)
            .OrderBy(reference => reference == treasure.Ref));
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
        Assert.True(source.IsTapped);
        Assert.Equal(countTreasures ? 3 : 5, ((Permanent)witness).GetEffectivePower());
        Assert.DoesNotContain(treasure, payer.Zones.Battlefield.CardsView);
    }

    [Fact]
    public async Task APlanDoesNotMoveLifePaymentAheadOfThePowerItRemoves()
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var source = (Permanent)game.Place(payer, Whisperer);
        source.ClearSummoningSickness();
        var witness = (Permanent)game.Place(payer, "Hill Giant");
        var boost = new PtFormula(Quantity.YourLife - Quantity.Of(payer.LifeTotal - 1), null);
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Source, new LayerPart.PtModify(boost)), Layer.PT_Modify, witness));
        var confluence = (Permanent)game.Place(payer, "Mana Confluence");
        var forest = game.Place(payer, "Forest");
        Assert.Equal(4, witness.GetEffectivePower());

        var request = TestPayments.Request(payer, "1UGG");
        var plan = Assert.IsType<PaymentPlan>(request.Proposal);
        var sources = plan.Activations.Select(use => use.Source).ToList();
        Assert.Contains(forest.Ref, sources);
        Assert.Contains(source.Ref, sources);
        Assert.Contains(confluence.Ref, sources);
        Assert.True(sources.IndexOf(source.Ref) < sources.IndexOf(confluence.Ref));
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
        Assert.Equal(3, witness.GetEffectivePower());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlainLandTapThatReducesPowerMustFollowTheFerociousActivation(bool readsUnspentMana)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var land = game.Place(payer, "Island");
        var source = (Permanent)game.Place(payer, Whisperer);
        source.ClearSummoningSickness();
        var witness = (Permanent)game.Place(payer, "Hill Giant");
        var affected = readsUnspentMana ? Selector.Source
            : Selector.SourceMatching(!ObjectFilter.OnTheBattlefield(ObjectFilter.Named(land.Name) & ObjectFilter.Tapped));
        var boost = readsUnspentMana
            ? new PtFormula(Quantity.Of(1) - Quantity.Unspent(ManaColor.Blue), null)
            : PtFormula.Of(1, 0);
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(affected, new LayerPart.PtModify(boost)),
            Layer.PT_Modify, witness));
        Assert.Equal(4, witness.GetEffectivePower());

        var request = TestPayments.Request(payer, "UGG");
        var plan = Assert.IsType<PaymentPlan>(request.Proposal);
        Assert.Equal([source.Ref, land.Ref], plan.Activations.Select(use => use.Source));
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimPlaysItsPrintedLine(string name) =>
        OnlyLiveControlledCreaturePowerEnablesThePrintedActivation(name, Family.LinesOf(name).Single().Reading.Parameters);

    private static async Task OnlyLiveControlledCreaturePowerEnablesThePrintedActivation(string name, string output)
    {
        using var game = NodePilot.Table.New(atLeast: 3);
        game.SetTurn(game.Alice, turn: 2);
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        game.Place(game.Bob, "Shivan Dragon");
        var witness = game.Place(game.Alice, new Creature("Elf witness", "", 3, 3, subtypes: [CardSubtype.Elf]));
        var lord = game.Place(game.Alice, new Creature("Elf lord", "", 1, 1));
        var mana = ManaCost.Parse(output);
        var ability = source.Abilities.OfType<ManaAbility>().Single(candidate => candidate.ManaGenerated == mana);

        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, ability));
        source.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();

        game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf));
        witness.GetEffectivePower().Should().Be(4);
        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, ability));

        source.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.CanPay(mana).Should().BeTrue();
        game.Alice.ManaPool.CanPay(ManaCost.Parse(output + "G")).Should().BeFalse();
        game.Services.Stack.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates(Whisperer, 2)]
    public async Task OrderedPaymentTestsThePrintedConditionBeforeTapping(bool sacrificeFirst)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, turn: 2);
        var source = (Permanent)game.Place(game.Alice, Whisperer);
        source.ClearSummoningSickness();
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var witness = game.Place(game.Alice, new Creature("Elf witness", "", 3, 3, subtypes: [CardSubtype.Elf]));
        var lord = game.Place(game.Alice, new Creature("Elf lord", "", 1, 1));
        game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf));
        witness.GetEffectivePower().Should().Be(4);

        var total = TotalCost.OfMana(ManaCost.Parse("WGG"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var ferocious = ManaAbilityUse.Of(source, 1);
        var sacrifice = ManaAbilityUse.Of(altar, 0) with { CostObjects = [lord] };
        var plan = Payment.PlanWith(total, context, sacrificeFirst ? [sacrifice, ferocious] : [ferocious, sacrifice]);

        Payment.Validate(total, plan, context).IsValid.Should().Be(!sacrificeFirst);
        (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().Be(!sacrificeFirst);
        source.IsTapped.Should().Be(!sacrificeFirst);
        lord.Zone.Should().Be(sacrificeFirst ? ZoneType.Battlefield : ZoneType.Graveyard);
        witness.GetEffectivePower().Should().Be(sacrificeFirst ? 4 : 3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AWhispererCopyCanSupplyItsOwnPowerBeforeTheTapCost(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Whisperer, Fanatic], repository, seats).Should().BeEmpty();

        var seat = new TestSeat(Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null,
            dave: seats == 4 ? seat : null, format: GameFormat.Commander, playersGame: true);
        var payer = game.Players[^1];
        game.SetTurn(game.Alice, turn: 2);
        var original = game.Place(game.Alice, Whisperer, ZoneType.Hand);
        game.AddMana(game.Alice, "GG");
        (await game.CastAsync(game.Alice, original)).Should().BeTrue();
        await game.ResolveAsync();
        game.SetTurn(payer, turn: 3);
        var copy = Assert.Single(TokenFactory.CreateCopies((Permanent)original, payer));
        var condition = Selector.SourceMatching(!ObjectFilter.Tapped);
        var boost = ContinuousEffectDef.Of(condition, new LayerPart.PtModify(PtFormula.Of(4, 0)));
        game.Services.Effects.Register(new DefinedStaticEffect(boost, Layer.PT_Modify, copy));
        var bear = game.Place(payer, "Grizzly Bears", ZoneType.Hand);
        var ferocious = copy.EffectiveAbilities.OfType<ManaAbility>()
            .Single(ability => ability.ManaGenerated == ManaCost.Parse("GG"));

        copy.GetEffectivePower().Should().Be(4);
        ferocious.CanActivate().Should().BeFalse();
        (await game.CastAsync(payer, bear)).Should().BeFalse();
        copy.IsTapped.Should().BeFalse();

        copy.ClearSummoningSickness();
        ferocious.CanActivate().Should().BeTrue();
        (await game.CastAsync(payer, bear)).Should().BeTrue();
        Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top).ManaSpent.From(copy.Ref).Should().Be(2);
        copy.IsTapped.Should().BeTrue();
        copy.GetEffectivePower().Should().Be(0);
        ((Permanent)original).IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task AStolenWhispererUsesItsCurrentControllersCreaturePower()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice, turn: 2);
        var source = (Permanent)game.Place(game.Alice, Whisperer);
        source.ClearSummoningSickness();
        game.Place(game.Alice, "Shivan Dragon");
        var ferocious = source.Abilities.OfType<ManaAbility>()
            .Single(ability => ability.ManaGenerated == ManaCost.Parse("GG"));
        ferocious.CanActivate().Should().BeTrue();

        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        source.ClearSummoningSickness();
        ferocious.CanActivate().Should().BeFalse();
        game.Place(game.Bob, "Shivan Dragon");
        ferocious.CanActivate().Should().BeTrue();
        game.SetTurn(game.Bob, turn: 3);
        (await game.ActAsync(game.Bob, new PriorityAction.ActivateManaAbility(source, ferocious))).Should().BeTrue();

        source.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        game.Bob.ManaPool.CanPay(ManaCost.Parse("GG")).Should().BeTrue();
    }

    [Fact]
    public async Task ThePaymentPromptAndBotReplayKeepTheOrderThatEnablesFerocious()
    {
        using var game = new TestGame();
        var payer = game.Alice;
        game.SetTurn(payer, turn: 2);
        var source = (Permanent)game.Place(payer, Whisperer);
        var witness = game.Place(payer, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("White mana witness", "{G}", 3, 3).WithSubtypes(CardSubtype.Elf)
                .WithAbility(new TapManaDef(Seq.Of("{W}"))).Build(), payer));
        var lord = game.Place(payer, new Creature("Elf lord", "", 1, 1));
        game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf, tappedOnly: true));
        source.ClearSummoningSickness();
        witness.ClearSummoningSickness();
        var request = TestPayments.Request(payer, "WGG");
        var context = game.Context(payer);
        var ferocious = source.Abilities.OfType<ManaAbility>()
            .Single(ability => ability.ManaGenerated == ManaCost.Parse("GG"));
        var order = new[] { witness.Ref, source.Ref };

        witness.GetEffectivePower().Should().Be(3);
        ferocious.CanActivate().Should().BeFalse();
        request.Proposal!.Activations.Select(use => use.Source).Should().Equal(order);
        var remote = new RemoteAgent(payer, id => id == source.InstanceId ? source : id == witness.InstanceId ? witness : null);
        var pending = remote.ChoosePaymentAsync(context, request);
        var proposed = remote.PendingPayload!.ManaPayment!.Proposal;
        proposed.Should().NotBeNull();
        proposed!.Activations.Select(use => use.PermanentId).Should().Equal(order.Select(reference => reference.CardId));
        proposed.Assignments.Should().HaveCount(3);
        remote.Submit(new ChooseManaCommand([], Plan: proposed) { PlayerId = payer.Id });
        request.Check(await pending.WaitAsync(HangGuard.Bound)).Should().BeNull();

        var bot = new BotPlayerAgent(payer, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 3842));
        var botAnswer = await bot.ChoosePaymentAsync(context, request);
        request.Check(botAnswer).Should().BeNull();
        var botPlan = botAnswer.Plan ?? request.Proposal;
        botPlan.Activations.Select(use => use.Source).Should().Equal(order);
        var payload = BotDecisionCodec.EncodePayment(PaymentAnswer.Of(botPlan), request);
        var replay = JsonSerializer.Deserialize<BotDecisionPayload>(JsonSerializer.Serialize(payload))!;
        var fork = SandboxGame.From(game.Players, new GameRandom(3842), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        fork.State.IsComplete.Should().BeTrue();
        using (fork.Driver.Open())
        {
            var forkPayer = fork.Game.Players.Single(player => player.Id == payer.Id);
            var forkContext = fork.Driver.ContextFor(forkPayer);
            var forkRequest = TestPayments.Request(forkPayer, "WGG");
            var decoded = BotDecisionCodec.DecodePayment(replay, forkContext, forkRequest);
            forkRequest.Check(decoded).Should().BeNull();
            var replayedPlan = decoded.Plan!;
            replayedPlan.Activations.Select(use => use.Source).Should().Equal(order);
            replayedPlan.Assignments.Select(assignment => assignment.Unit.Source)
                .Should().BeEquivalentTo([witness.Ref, source.Ref, source.Ref]);
            (await Payment.ExecuteAsync(forkRequest.Cost, replayedPlan, forkRequest.Context, forkContext)).Paid.Should().BeTrue();
            forkPayer.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(card => order.Contains(card.Ref)).Should().HaveCount(2).And.OnlyContain(card => card.IsTapped);
            forkPayer.ManaPool.IsEmpty.Should().BeTrue();
        }

        witness.IsTapped.Should().BeFalse();
        source.IsTapped.Should().BeFalse();
        game.SetAgent(payer, bot);
        var spell = game.Place(payer, "Loxodon Smiter", ZoneType.Hand);
        (await game.CastAsync(payer, spell)).Should().BeTrue();
        var spent = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top).ManaSpent;
        spent.From(witness.Ref).Should().Be(1);
        spent.From(source.Ref).Should().Be(2);
        payer.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public Task FanaticTestsTheSameThresholdWithFourGreen() =>
        OnlyLiveControlledCreaturePowerEnablesThePrintedActivation(Fanatic, "GGGG");

    [Fact]
    public async Task CauldronGrantsTheConditionAlongsideTheManaAbility()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, turn: 2);
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bearer.ClearSummoningSickness();
        var donor = game.Place(game.Bob, Whisperer, ZoneType.Graveyard);
        var cauldron = game.Place(game.Alice, "Agatha's Soul Cauldron");
        var exile = Assert.Single(cauldron.Abilities.OfType<ActivatedAbility>());
        game.Script(game.Alice).QueueTargets([donor]);
        game.Script(game.Alice).QueueTargets([bearer]);

        (await game.ActivateAsync(game.Alice, exile, donor)).Should().BeTrue();
        await game.ResolveAsync();

        donor.Zone.Should().Be(ZoneType.Exile);
        bearer.GetEffectivePower().Should().Be(3);
        var abilities = bearer.EffectiveAbilities.OfType<ManaAbility>().ToArray();
        abilities.Select(ability => ability.ManaGenerated).Should().BeEquivalentTo([ManaCost.Parse("G"), ManaCost.Parse("GG")]);
        var ferocious = abilities.Single(candidate => candidate.ManaGenerated == ManaCost.Parse("GG"));
        ferocious.Source.Should().BeSameAs(bearer);
        ferocious.CanActivate().Should().BeFalse();

        game.Place(game.Alice, "Shivan Dragon");
        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(bearer, ferocious));
        bearer.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.CanPay(ManaCost.Parse("GG")).Should().BeTrue();
    }
}
