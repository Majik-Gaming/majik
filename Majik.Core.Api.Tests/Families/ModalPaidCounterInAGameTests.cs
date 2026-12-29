using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("the counter mode of spells that let the target's controller pay to keep their spell")]
public sealed class ModalPaidCounterInAGameTests
{
    private static readonly (string Name, string Mana, int Mode, int Tax)[] Counters =
    [
        ("Confusticate and Bebother", "2U", 0, 4),
        ("Izzet Charm", "UR", 0, 2),
        ("Soul Read", "3U", 0, 4),
    ];

    public static TheoryData<string, string, int, int, int, string> PaymentCases()
    {
        var data = new TheoryData<string, string, int, int, int, string>();
        foreach (var (name, mana, mode, tax) in Counters)
        foreach (var seats in new[] { 2, 4 })
        foreach (var choice in new[] { "pay", "decline", "uncounterable" })
            data.Add(name, mana, mode, tax, seats, choice);
        return data;
    }

    // CR 118.12a, 701.6a and 700.2c — the price belongs to this mode and is offered only during resolution.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(PaymentCases))]
    public async Task TheCounterModeOffersTheRightPlayerItsPrintedPrice(string name, string mana, int mode, int tax,
        int seats, string choice)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Alice, "Sphere of Resistance");
        var caster = game.Players[^1];
        var uncounterable = choice == "uncounterable";
        game.SetTurn(caster, StepStateType.PreCombatMain);
        var target = game.Place(caster, uncounterable ? "Supreme Verdict" : "Shock", ZoneType.Hand);
        var creature = game.Place(game.Alice, "Craw Wurm");
        game.AddMana(caster, uncounterable ? "{2}{W}{W}{U}" : "{1}{R}");
        Assert.True(await game.CastAsync(caster, target, uncounterable ? [] : [game.Alice]));
        var lands = Enumerable.Range(0, tax).Select(_ => (Permanent)game.Place(caster, "Forest")).ToArray();
        var counter = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana + "{1}");
        game.Script(game.Alice).QueueMode(mode);
        game.Script(caster).QueueYesNo(choice == "pay");
        var log = new DecisionLog();
        log.Attach(game.Game);

        Assert.True(await game.CastAsync(game.Alice, counter, game.Services.Stack.Top!));
        Assert.Empty(PaymentOffers(log));
        await game.ResolveAsync();

        var offer = Assert.Single(PaymentOffers(log));
        Assert.Same(caster, offer.Payer);
        Assert.Equal(tax, offer.Mana.CheapestTotal);
        Assert.All(lands, land => Assert.Equal(choice == "pay", land.IsTapped));
        Assert.Equal(choice == "pay" ? 18 : 20, game.Alice.LifeTotal);
        Assert.Equal(uncounterable ? ZoneType.Graveyard : ZoneType.Battlefield, creature.Zone);
    }

    public static TheoryData<string, string, int, int, bool, bool> BotCases()
    {
        var data = new TheoryData<string, string, int, int, bool, bool>();
        foreach (var (name, mana, _, tax) in Counters)
        foreach (var seats in new[] { 2, 4 })
        foreach (var shipped in new[] { false, true })
        foreach (var payable in new[] { false, true })
            data.Add(name, mana, tax, seats, shipped, payable);
        return data;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(BotCases))]
    public async Task BothBotsUseTheCounterOnlyWhenItCanStopTheSpell(string name, string mana, int tax, int seats,
        bool shipped, bool payable)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var defender = game.Alice;
        var caster = game.Players[^1];
        game.SetTurn(caster);
        game.AddMana(caster, "4R");
        Assert.True(await game.CastAsync(caster, game.Place(caster, "Lava Axe", ZoneType.Hand), defender));
        game.Place(defender, "Craw Wurm");
        game.Place(caster, "Llanowar Elves");
        for (var i = 0; i < 6; i++) game.Place(defender, "Island", ZoneType.Library);
        var counter = game.Place(defender, name, ZoneType.Hand);
        game.AddMana(defender, mana);
        if (payable)
            for (var i = 0; i < tax + 3; i++) game.Place(caster, "Forest");
        game.SetAgent(defender, MakeBot(defender, shipped));
        game.Script(caster).QueueYesNo(true);
        var log = new DecisionLog();
        log.Attach(game.Game);

        Assert.True(await game.CastAsync(defender, counter));
        await game.ResolveAsync();

        Assert.Empty(PaymentOffers(log));
        Assert.Equal(payable ? 15 : 20, defender.LifeTotal);
    }
    // CR 700.2a — choosing a mode that requires a target needs a legal target already.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task IzzetCharmDoesNotOfferItsDamageModeWithoutACreature(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var counter = game.Place(game.Alice, "Izzet Charm", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UR");
        game.Script(game.Alice).QueueMode(2);
        var log = new DecisionLog();
        log.Attach(game.Game);

        Assert.True(await game.CastAsync(game.Alice, counter));

        var modes = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseOption>()
            .Where(decision => decision.Context.Reason == DecisionReason.Modes));
        Assert.Equal("Izzet Charm deals 2 damage to target creature.", modes.Options[1]);
        Assert.False(modes.Check([1]).IsLegal);
        Assert.True(modes.Check([2]).IsLegal);
    }

    private static IEnumerable<PaymentOffer> PaymentOffers(DecisionLog log) =>
        log.Entries.Select(entry => (entry.Decision as YesNo)?.Offer).OfType<PaymentOffer>();

    private static IPlayerAgent MakeBot(Player seat, bool shipped) => shipped
        ? new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: 13, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
