using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 702.35a — madness is a triggered ability: cast the exiled card as it resolves, or put it
/// into the graveyard. Real games through the facade.</summary>
public sealed class MadnessInAGameTests
{
    private const string Decline = "Don't cast it";

    private static readonly string[] SevenLands =
        ["Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes"];

    private static LiveTable Table(int seats, Seat alice) => seats == 2
        ? LiveTable.Create(alice, new Seat())
        : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());

    private static List<(StepStateType Step, bool Alice, int Stack)> Windows(LiveTable table)
    {
        var windows = new List<(StepStateType, bool, int)>();
        table.Observe = p =>
        {
            if (p.LegalActions is not null)
                windows.Add((table.Facade.CurrentPhase, p.PlayerId == table.Alice.Id, table.StackCount));
        };
        return windows;
    }

    // Alice holds the named cards and enough lands to make eight or more, so her cleanup discards them.
    private static LiveTable Overfull(int seats, string[] discarded, params string[] battlefield) =>
        Table(seats, new Seat(Hand: [.. discarded, .. SevenLands], Battlefield: battlefield));

    private static List<ICard> Discarding(LiveTable table, params string[] names)
    {
        var cards = names.Select(n => table.In(table.Alice, ZoneType.Hand, n)).ToList();
        table.PreferTargets.AddRange(cards.Select(c => c.InstanceId));
        table.ChoiceTake = cards.Count;
        return cards;
    }

    private static List<PromptDto> CastOffers(LiveTable table) =>
        table.Prompts.Where(p => p.ModeOptions?.Any(o => o.Text == Decline) == true).ToList();

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DeclinedInCleanup_ThereIsPriority_AndTheCardIsInTheGraveyardBeforeTheNextTurn(int seats)
    {
        var table = Overfull(seats, ["Blazing Rootwalla"]);
        using var facade = table.Facade;
        var rootwalla = Discarding(table, "Blazing Rootwalla")[0];
        table.ModeAnswer = 1;
        var windows = Windows(table);
        var cleanups = 0;
        ZoneType? atTheNextTurn = null;
        facade.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == StepStateType.Cleanup) cleanups++;
            if (e.StepType == StepStateType.Upkeep && e.Player != table.Alice) atTheNextTurn ??= rootwalla.Zone;
        });

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Empty(table.Problems);
        // CR 514.3a — the trigger is on the stack and each player gets priority with it, then another cleanup.
        Assert.Equal(seats, windows.Count(w => w.Step == StepStateType.Cleanup && w.Stack == 1));
        Assert.True(cleanups >= 2);
        Assert.Equal("Cast Blazing Rootwalla for Madness {0}", Assert.Single(CastOffers(table)).ModeOptions![0].Text);
        Assert.Equal(ZoneType.Graveyard, atTheNextTurn);
    }

    [Fact]
    public async Task CastInCleanup_ItResolvesInThatCleanup()
    {
        var table = Overfull(2, ["Blazing Rootwalla"]);
        using var facade = table.Facade;
        var rootwalla = Discarding(table, "Blazing Rootwalla")[0];
        ZoneType? atTheNextTurn = null;
        facade.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == StepStateType.Upkeep && e.Player != table.Alice) atTheNextTurn ??= rootwalla.Zone;
        });

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Battlefield, atTheNextTurn);
        Assert.True(((Card)rootwalla).WasCastForMadnessCost);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASpellWithNoLegalTargetIsNotOffered(bool aCreature)
    {
        var table = Overfull(2, ["Distemper of the Blood"],
            aCreature ? ["Mountain", "Grizzly Bears"] : ["Mountain"]);
        using var facade = table.Facade;
        var distemper = Discarding(table, "Distemper of the Blood")[0];
        var toStack = 0;
        facade.EventBus.Subscribe<CardMovedEvent>(e => { if (e.Card == distemper && e.ToZone == ZoneType.Stack) toStack++; });

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.Equal(aCreature ? 1 : 0, CastOffers(table).Count);
        Assert.Equal(aCreature ? 1 : 0, toStack);
        Assert.Equal(ZoneType.Graveyard, distemper.Zone);
    }

    [Fact]
    public async Task ACostThatCannotBePaidEndsInTheGraveyard()
    {
        var table = Overfull(2, ["Fiery Temper"]);
        using var facade = table.Facade;
        var temper = Discarding(table, "Fiery Temper")[0];

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Equal(ZoneType.Graveyard, temper.Zone);
        Assert.Equal(20, table.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task MadnessUsesThePrintedPriceWithTaxesAndDiscounts(bool extraLand, bool discount)
    {
        var battlefield = new List<string> { "Mountain", "Thalia, Guardian of Thraben" };
        if (extraLand) battlefield.Add("Mountain");
        if (discount) battlefield.Add("Goblin Electromancer");
        var table = Overfull(2, ["Fiery Temper"], [.. battlefield]);
        using var facade = table.Facade;
        Discarding(table, "Fiery Temper");

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Empty(table.Problems);
        var affordable = extraLand || discount;
        Assert.Equal(affordable ? 1 : 0, CastOffers(table).Count);
        Assert.Equal(affordable ? 17 : 20, table.Bob.LifeTotal);
    }

    [Fact]
    public async Task SeveralDiscardedTogetherAreEachDecided()
    {
        var table = Overfull(2, ["Blazing Rootwalla", "Fiery Temper"], "Mountain");
        using var facade = table.Facade;
        var cards = Discarding(table, "Blazing Rootwalla", "Fiery Temper");

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.Equal(2, CastOffers(table).Count);
        Assert.Equal(ZoneType.Battlefield, cards[0].Zone);
        Assert.Equal(ZoneType.Graveyard, cards[1].Zone);
        Assert.Equal(17, table.Bob.LifeTotal);
    }

    [Fact]
    public async Task ACounteredTriggerLeavesTheCardInExile()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Blazing Rootwalla", .. SevenLands]),
            new Seat(Hand: ["Tale's End"], Battlefield: ["Island", "Island"]));
        using var facade = table.Facade;
        var rootwalla = Discarding(table, "Blazing Rootwalla")[0];
        var stifle = table.In(table.Bob, ZoneType.Hand, "Tale's End");
        var cast = false;

        await table.RunAsync(_ => null, _ =>
        {
            if (cast || table.StackCount == 0) return null;
            cast = true;
            return LiveTable.Cast(stifle);
        }, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.True(cast);
        // CR 702.35a — the ability that would put it into the graveyard never resolved.
        Assert.Equal(ZoneType.Exile, rootwalla.Zone);
        Assert.Empty(CastOffers(table));
    }

    // CR 800.4a — the ability of a player who has left the game leaves with them.
    [Fact]
    public async Task APlayerWhoLosesWithTheTriggerWaitingIsNotAsked()
    {
        var table = Overfull(4, ["Blazing Rootwalla"]);
        using var facade = table.Facade;
        Discarding(table, "Blazing Rootwalla");
        Task? concession = null;

        // She concedes while the next player holds priority over her madness ability.
        await table.RunAsync(_ => null, _ =>
        {
            if (concession is null && facade.CurrentPhase == StepStateType.Cleanup && table.StackCount > 0)
                concession = facade.ConcedeAsync(table.Alice.Id);
            return null;
        }, maxTurns: 2);

        Assert.NotNull(concession);
        await concession;
        // The departure can close the prompt that was being passed.
        Assert.All(table.Problems, problem => Assert.StartsWith("PassPriorityCommand rejected", problem));
        Assert.Empty(CastOffers(table));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DiscardedInAMainPhase_ItIsDecidedAtOnce_NotLater(bool cast)
    {
        var table = Table(2, new Seat(Hand: ["Faithless Looting", "Fiery Temper", "Memnite"],
            Library: ["Wastes", "Wastes"], Battlefield: ["Mountain", "Mountain"]));
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var temper = table.In(table.Alice, ZoneType.Hand, "Fiery Temper");
        var looting = table.In(table.Alice, ZoneType.Hand, "Faithless Looting");
        table.PreferTargets.Add(temper.InstanceId);
        table.PreferTargets.Add(table.In(table.Alice, ZoneType.Hand, "Memnite").InstanceId);
        table.ChoiceTake = 2;
        if (!cast) table.ModeAnswer = 1;
        var offeredAgain = false;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(looting), () =>
        {
            offeredAgain = table.Prompts[^1].LegalActions!.CastableCardIds.Contains(temper.InstanceId);
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.Single(CastOffers(table));
        Assert.False(offeredAgain);
        Assert.Equal(ZoneType.Graveyard, temper.Zone);
        Assert.Equal(cast ? 17 : 20, table.Bob.LifeTotal);
    }

    // CR 734.1 — a cast backed out of was not made, so the card is put into the graveyard.
    [Theory]
    [InlineData(nameof(ChooseTargetsCommand))]
    [InlineData(nameof(ChooseManaCommand))]
    public async Task ACastBackedOutOf_PutsTheCardIntoTheGraveyard(string at)
    {
        var table = Overfull(2, ["Fiery Temper"], "Mountain");
        using var facade = table.Facade;
        var temper = Discarding(table, "Fiery Temper")[0];
        var backedOut = 0;
        table.CancelAt = p => p.ExpectedKinds.Contains(at) && ++backedOut > 0;

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.Equal(1, backedOut);
        Assert.Equal(ZoneType.Graveyard, temper.Zone);
        Assert.Equal(20, table.Bob.LifeTotal);
    }

    // CR 614.6 — the move into the graveyard is replaced, and the card is not offered again.
    [Fact]
    public async Task ADeclinedCardThatCannotReachTheGraveyard_IsAskedAboutOnce()
    {
        var table = Overfull(4, ["Blazing Rootwalla"], "Rest in Peace");
        using var facade = table.Facade;
        var rootwalla = Discarding(table, "Blazing Rootwalla")[0];
        table.Observe = prompt =>
        {
            table.ModeAnswer = prompt.ModeOptions?.FirstOrDefault(option => option.Text == Decline)?.Index
                ?? prompt.ModeOptions?.FirstOrDefault(option => option.Text.StartsWith("Madness:", StringComparison.Ordinal))?.Index;
        };

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.Single(CastOffers(table));
        Assert.Equal(ZoneType.Exile, rootwalla.Zone);
    }

    // CR 514.3a, 514.1, 514.2 — a card drawn in cleanup is discarded in the next one; the pump ended in the first.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheNextCleanupChecksTheHandAgain(int seats)
    {
        var table = Table(seats, new Seat(Hand: ["Nagging Thoughts", "Giant Growth", .. SevenLands],
            Battlefield: ["Forest", "Island", "Island", "Grizzly Bears"], Library: ["Wastes", "Wastes"]));
        using var facade = table.Facade;
        var bears = (Creature)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var growth = table.In(table.Alice, ZoneType.Hand, "Giant Growth");
        table.PreferTargets.AddRange([table.In(table.Alice, ZoneType.Hand, "Nagging Thoughts").InstanceId, bears.InstanceId]);
        var powerAtCleanup = new List<int>();
        facade.EventBus.Subscribe<StepStartedEvent>(e => { if (e.StepType == StepStateType.Cleanup) powerAtCleanup.Add(bears.Power); });

        await table.RunAsync(table.InMain(() => LiveTable.Cast(growth)));

        Assert.Empty(table.Problems);
        Assert.Equal([5, 2], powerAtCleanup);
        Assert.Equal(7, table.Alice.Zones.Hand.GetCards().Count());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnOpponentsEffectOnTheirTurn_LetsTheOwnerCastASorcerySpeedCard(int seats)
    {
        var alice = new Seat(Hand: ["Kitchen Imp", "Memnite"], Battlefield: ["Swamp"]);
        var bob = new Seat(Hand: ["Mind Rot"], Battlefield: ["Swamp", "Swamp", "Swamp"]);
        var table = seats == 2
            ? LiveTable.Create(alice, bob)
            : LiveTable.Create(alice, bob, new Seat(), new Seat());
        using var facade = table.Facade;
        var imp = table.In(table.Alice, ZoneType.Hand, "Kitchen Imp");
        var rot = table.In(table.Bob, ZoneType.Hand, "Mind Rot");
        table.PreferTargets.AddRange([table.Alice.Id, imp.InstanceId, table.In(table.Alice, ZoneType.Hand, "Memnite").InstanceId]);
        table.ChoiceTake = 2;
        var cast = false;

        await table.RunAsync(_ => null, _ =>
        {
            if (cast || facade.ActivePlayerId != table.Bob.Id || !table.IsMain) return null;
            cast = true;
            return LiveTable.Cast(rot);
        }, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.True(cast);
        Assert.Equal(table.Alice.Id, Assert.Single(CastOffers(table)).PlayerId);
        Assert.Equal(ZoneType.Battlefield, imp.Zone);
    }
}
