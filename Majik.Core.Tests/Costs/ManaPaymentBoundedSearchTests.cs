using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5903 — the two cases that still multiplied the search in order: a mana
/// ability with a read the search cannot make (CR 601.2g: tap only, it goes
/// before anything is paid; Crypt of Agadeem's priced line declares its read),
/// and damage beside a life payment at low life (CR 119.4, 120.3: a life
/// payment with no price of its own is made before any damage). States are
/// asserted, never time (#5435).
/// </summary>
public sealed class ManaPaymentBoundedSearchTests(ITestOutputHelper output)
{
    private static readonly string[] Painlands =
    [
        "Underground River", "Shivan Reef", "Adarkar Wastes", "Yavimaya Coast", "Karplusan Forest", "Caves of Koilos",
    ];

    private static List<ICard> Place(TestGame game, string name, int count = 1) =>
        Enumerable.Range(0, count).Select(_ => (ICard)game.Place(game.Alice, name)).ToList();

    private static void PlacePainlands(TestGame game, int count)
    {
        for (var i = 0; i < count; i++) game.Place(game.Alice, Painlands[i % Painlands.Length]);
    }

    /// <summary>Channel's permission as its resolution grants it (CR 605.3a).</summary>
    private static void Channel(TestGame game) =>
        game.Alice.GrantManaPaymentPermission(
            new ManaPaymentPermission(game.Alice, "Channel", ManaCost.Parse("C"), 1));

    private (bool Ok, SourceChoice Payment, long States) Ask(TestGame game, string cost)
    {
        ManaPaymentResolver.ResetSearchStates();
        var ok = new ManaPaymentResolver(game.Services.Effects)
            .TryAutoSelectSources(game.Alice, ManaCost.Parse(cost), out var payment);
        var states = ManaPaymentResolver.SearchStatesTotal;
        output.WriteLine($"auto-pay {cost}: {(ok ? $"yes, {payment.Steps!.Count} steps" : "no")}, {states} states, "
            + $"{ManaPaymentResolver.OrderedSearchStatesTotal} ordered");
        return (ok, payment, states);
    }

    private long Offer(TestGame game, string cost, bool pays)
    {
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        ManaPaymentResolver.ResetSearchStates();
        var affordable = new ManaAvailability(resolver.Context(game.Alice))
            .CanPayWithAnySource(ManaCost.Parse(cost), ManaSpendContext.None);
        var states = ManaPaymentResolver.SearchStatesTotal;
        output.WriteLine($"offer {cost}: {affordable}, {states} states");
        affordable.Should().Be(pays);
        return states;
    }

    /// <summary>The planned steps, activated in order, pay the cost (CR 601.2g-h).</summary>
    private static async Task Carry(TestGame game, SourceChoice payment, string cost)
    {
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        using var scope = game.Game.EnterScope();
        foreach (var step in payment.Steps!)
            (await resolver.TryProduceAsync(step, game.Alice, null, default, () => { })).Should()
                .NotBeNull("{0} is activated in the planned order", ((ICard)step.Source).Name);
        game.Alice.ManaPool.CanPay(ManaCost.Parse(cost)).Should().BeTrue();
    }

    [Theory]
    [InlineData(20, true, 6, "{30}{U}{B}")]
    [InlineData(20, false, 6, "{30}{U}{B}")]
    [InlineData(20, true, 4, "{30}{U}{B}")]
    [InlineData(10, true, 4, "{20}{U}{B}")]
    [InlineData(5, true, 6, "{12}{U}{B}")]
    public void ChannelBesidePainlands_RefusesAnUnpayableCostWithinTheBound(int life, bool signet, int painlands, string cost)
    {
        using var game = new TestGame(new(Life: life));
        if (signet) Place(game, "Dimir Signet");
        PlacePainlands(game, painlands);
        Channel(game);

        Offer(game, cost, pays: false).Should().BeLessThan(5_000);
        var answer = Ask(game, cost);

        answer.Ok.Should().BeFalse();
        // Auto-pay asks once for each tier of costs, up to one a source.
        answer.States.Should().BeLessThan(20_000);
    }

    [Theory]
    [InlineData(20, true, "{16}{U}{B}")]
    [InlineData(20, false, "{20}")]
    [InlineData(5, true, "{9}{U}{B}")]
    [InlineData(1, true, "{6}{U}{B}")]
    [InlineData(100, false, "{60}")]
    public async Task ChannelBesidePainlands_PaysWithinTheBound(int life, bool signet, string cost)
    {
        using var game = new TestGame(new(Life: life));
        if (signet) Place(game, "Dimir Signet");
        PlacePainlands(game, 6);
        Channel(game);

        Offer(game, cost, pays: true).Should().BeLessThan(5_000);
        var answer = Ask(game, cost);

        answer.Ok.Should().BeTrue();
        answer.States.Should().BeLessThan(20_000);
        await Carry(game, answer.Payment, cost);
    }

    // Channel's chain stops where its mana stops being of use, not at the life
    // total.
    [Fact]
    public void ChannelsChain_DoesNotGrowWithTheLifeTotal()
    {
        long States(int life)
        {
            using var game = new TestGame(new(Life: life));
            Place(game, "Dimir Signet");
            PlacePainlands(game, 4);
            Channel(game);
            return Offer(game, $"{{{8}}}{{G}}{{G}}{{G}}", pays: false);
        }

        States(1_000).Should().Be(States(100));
    }

    // CR 119.4, 120.3 — 3 life: the Spire's life is paid before the painlands'
    // damage, so they are decided first here too.
    [Theory]
    [InlineData(3, "{6}{U}{B}", false)]
    [InlineData(3, "{5}{U}{B}", true)]
    [InlineData(1, "{5}{U}{B}", true)]
    public async Task SpireOfIndustryBesidePainlands_AtLowLife_IsAnsweredWithinTheBound(int life, string cost, bool pays)
    {
        using var game = new TestGame(new(Life: life));
        Place(game, "Dimir Signet");
        Place(game, "Spire of Industry");
        PlacePainlands(game, 4);
        Place(game, "Mana Confluence");

        var answer = Ask(game, cost);

        answer.Ok.Should().Be(pays);
        answer.States.Should().BeLessThan(5_000);
        if (pays) await Carry(game, answer.Payment, cost);
    }

    // CR 119.4 — one life, and the only coloured mana: the Spire is activated
    // before the painland's damage takes it.
    [Theory]
    [InlineData("{R}{R}")]
    [InlineData("{U}{R}{R}")]
    public async Task AtOneLife_TheSpireGoesBeforeTheDamage(string cost)
    {
        using var game = new TestGame(new(Life: 1));
        Place(game, "Dimir Signet");
        Place(game, "Spire of Industry");
        Place(game, "Shivan Reef");
        Place(game, "Underground River");

        var answer = Ask(game, cost);

        answer.Ok.Should().BeTrue();
        await Carry(game, answer.Payment, cost);
    }

    [Theory]
    [InlineData(6, "{8}{U}{B}", false)]
    [InlineData(6, "{7}{U}{B}", true)]
    [InlineData(4, "{6}{U}{B}", false)]
    public async Task ReflectingPoolBesidePainlands_IsAnsweredWithinTheBound(int painlands, string cost, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        Place(game, "Reflecting Pool");
        PlacePainlands(game, painlands);
        Place(game, "Mana Confluence");

        var answer = Ask(game, cost);

        answer.Ok.Should().Be(pays);
        answer.States.Should().BeLessThan(5_000);
        if (pays) await Carry(game, answer.Payment, cost);
    }

    // The other tap-only reads: each makes its mana before anything is paid.
    [Theory]
    [InlineData("Fellwar Stone")]
    [InlineData("Exotic Orchard")]
    [InlineData("Marwyn, the Nurturer")]
    public async Task ATapOnlyRead_BesidePainlands_IsAnsweredWithinTheBound(string name)
    {
        const string payable = "{7}{U}{B}", tooDear = "{8}{U}{B}";
        using var game = new TestGame();
        game.Place(game.Bob, "Island");
        Place(game, "Dimir Signet");
        // The two that reflect an opponent's lands are built with the players
        // to look at; by name alone they see none.
        Func<IReadOnlyList<Player>> players = () => [game.Alice, game.Bob];
        if (name == "Fellwar Stone") game.Place(game.Alice, FellwarStoneFactory.Create(game.Alice, players));
        else if (name == "Exotic Orchard") game.Place(game.Alice, ExoticOrchardFactory.Create(game.Alice, players));
        else Place(game, name);
        PlacePainlands(game, 6);
        Place(game, "Mana Confluence");

        var refused = Ask(game, tooDear);
        var answer = Ask(game, payable);

        refused.Ok.Should().BeFalse();
        refused.States.Should().BeLessThan(5_000);
        answer.Ok.Should().BeTrue();
        answer.States.Should().BeLessThan(5_000);
        await Carry(game, answer.Payment, payable);
    }

    // Heritage Druid makes Marwyn (an Elf) a tap choice, so it stays in the
    // search in order: it is still activated before the life and damage.
    [Theory]
    [InlineData("{9}{U}{B}", true)]
    [InlineData("{14}{U}{B}", false)]
    public async Task ATapOnlyReadAnotherCostMayTap_GoesBeforeThePayments(string cost, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        Place(game, "Marwyn, the Nurturer");
        Place(game, "Heritage Druid");
        Place(game, "Elvish Mystic", 2);
        PlacePainlands(game, 4);
        Place(game, "Mana Confluence", 2);

        var answer = Ask(game, cost);

        answer.Ok.Should().Be(pays);
        answer.States.Should().BeLessThan(20_000);
        if (pays) await Carry(game, answer.Payment, cost);
    }

    // Crypt of Agadeem's {2} line needs feeders: its graveyard read is declared,
    // so paid life or damage does not bar it.
    [Theory]
    [InlineData("{8}{B}{B}", false)]
    [InlineData("{5}{B}{B}{B}", true)]
    public async Task CryptOfAgadeemBesidePainlands_IsAnsweredWithinTheBound(string cost, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        var crypt = (Permanent)Place(game, "Crypt of Agadeem")[0];
        PlacePainlands(game, 4);
        Place(game, "Mana Confluence");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Walking Corpse", ZoneType.Graveyard);
        crypt.IsTapped.Should().BeFalse();

        var answer = Ask(game, cost);

        answer.Ok.Should().Be(pays);
        answer.States.Should().BeLessThan(5_000);
        if (pays) await Carry(game, answer.Payment, cost);
    }

    // The search moves no card into a graveyard, so a graveyard read is never
    // worth more in it than it is now: a cost the sources cannot reach is
    // refused without the search in order, as for any fixed output.
    [Fact]
    public void CryptOfAgadeem_DoesNotSendAnUnreachableCostToTheOrderedSearch()
    {
        using var game = new TestGame();
        Place(game, "Crypt of Agadeem");
        Place(game, "Spire of Industry");
        Place(game, "Dimir Signet");
        PlacePainlands(game, 4);
        game.Place(game.Alice, "Walking Corpse", ZoneType.Graveyard);

        Offer(game, "{20}{B}", pays: false);
        var answer = Ask(game, "{20}{B}");

        answer.Ok.Should().BeFalse();
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().Be(0);
    }

    // CR 109.5 — "your graveyard" is the graveyard of whoever controls the land.
    [Fact]
    public void CryptOfAgadeem_CountsItsControllersGraveyard()
    {
        using var game = new TestGame();
        var crypt = (Permanent)Place(game, "Crypt of Agadeem")[0];
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Walking Corpse", ZoneType.Graveyard);
        game.Place(game.Bob, "Walking Corpse", ZoneType.Graveyard);
        var counted = crypt.Abilities.OfType<ManaAbility>().Single(a => a.OutputRead is not null);

        counted.ManaGenerated.TotalValue.Should().Be(3);
        crypt.ChangeController(game.Bob);

        counted.ManaGenerated.TotalValue.Should().Be(1);
    }
}
