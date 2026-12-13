using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #4618 — CR 616.1: when two replacement effects apply to the same event, the
/// affected player (or the affected object's controller) chooses the order.
/// One implementation, for every action; a "can't" comes first (CR 614.17).
/// One real game per kind of action with two applicable replacements. Counters
/// are covered by <see cref="CounterAmountReplacementsInAGameTests"/>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ReplacementOrderPerActionInAGameTests
{
    private const string Kalitas = "Kalitas, Traitor of Ghet";
    private const string RestInPeace = "Rest in Peace";
    private const string Leyline = "Leyline of the Void";
    private const string Dauthi = "Dauthi Voidwalker";
    private const string Bears = "Grizzly Bears";

    // ---- damage ------------------------------------------------------------

    // Furnace of Rath doubles it; Bob's Gisela prevents half of what he takes.
    [Theory]
    [InlineData(0, 18)] // Gisela first: 3 -> 1 -> 2
    [InlineData(1, 17)] // Furnace first: 3 -> 6 -> 3
    [InlineData(2, 18)] // Refused index, then choose the first order.
    public async Task Damage_ThePlayerBeingDealtItOrdersTheReplacements(int answer, int life)
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain", "Furnace of Rath"]),
            new Seat(Battlefield: ["Gisela, Blade of Goldnight"]));
        var bolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        t.PreferTargets.Add(t.Bob.Id);
        t.ModeAnswer = answer;
        t.Observe = p =>
        {
            if (p.ModeOptions?.Count == 2) t.Bob.LifeTotal.Should().Be(20);
        };

        await t.RunAsync(t.InMain(() => LiveTable.Cast(bolt)));

        if (answer == 2)
            t.Problems.Should().ContainSingle().Which.Should().Contain("there is no option 2");
        else t.Problems.Should().BeEmpty();
        var order = OrderPrompts(t).Should().ContainSingle().Subject;
        order.PlayerId.Should().Be(t.Bob.Id, "the affected player, not the caster (CR 616.1)");
        order.ModeOptions!.Select(o => o.Text).Should().Equal(
            "Gisela, Blade of Goldnight, then Furnace of Rath: 2 damage is dealt to Bob",
            "Furnace of Rath, then Gisela, Blade of Goldnight: 3 damage is dealt to Bob");
        t.Bob.LifeTotal.Should().Be(life);
    }

    // ---- life gain ---------------------------------------------------------

    [Fact]
    public async Task ARefusedOrderDoesNotConsumeAOneUseShield()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Lightning Bolt"], Battlefield: ["Mountain", "Mountain", "Furnace of Rath"]),
            new Seat());
        var prevented = new List<int>();
        t.Facade.Game.Services.Replacements.Register(
            new PreventNextDamageFromChosenSourceShield(t.Bob, (amount, _) => prevented.Add(amount)));
        t.PreferTargets.Add(t.Bob.Id);
        t.ModeAnswer = 2;
        t.Observe = p =>
        {
            if (p.ModeOptions?.Count == 2) prevented.Should().BeEmpty();
        };
        await t.RunAsync(_ => t.IsMain && t.StackCount == 0 &&
            t.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == "Lightning Bolt") is { } bolt
            ? LiveTable.Cast(bolt) : null);

        t.Problems.Should().ContainSingle().Which.Should().Contain("there is no option 2");
        OrderPrompts(t).Should().ContainSingle();
        prevented.Should().ContainSingle().Which.Should().BeOneOf(3, 6);
        t.Bob.LifeTotal.Should().Be(14);
    }


    // Kitchen Finks gains 2 when it returns. Two Boon Reflections: the order
    // makes no difference. Sunspine Lynx: nothing is gained, so there is no
    // gain to double (CR 119.7, 614.17).
    [Theory]
    [InlineData(new[] { "Boon Reflection", "Boon Reflection" }, 28)]
    [InlineData(new[] { "Boon Reflection", "Sunspine Lynx" }, 20)]
    public async Task LifeGain_WithTwoReplacements_NothingToChoose(string[] others, int life)
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Kitchen Finks", "Viscera Seer", .. others]),
            new Seat());
        var seer = t.In(t.Alice, ZoneType.Battlefield, "Viscera Seer");
        t.PreferTargets.Add(t.In(t.Alice, ZoneType.Battlefield, "Kitchen Finks").InstanceId);

        await t.RunAsync(Activate(t, seer));

        t.Problems.Should().BeEmpty();
        t.Alice.LifeTotal.Should().Be(life);
        OrderPrompts(t).Should().BeEmpty();
    }

    // ---- tokens ------------------------------------------------------------

    [Fact]
    public async Task TokenCreation_WithTwoDoublers_MakesFourTimesAsMany_NothingToChoose()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Raise the Alarm"], Battlefield: ["Plains", "Plains", "Doubling Season", "Parallel Lives"]),
            new Seat());
        var alarm = t.In(t.Alice, ZoneType.Hand, "Raise the Alarm");

        await t.RunAsync(t.InMain(() => LiveTable.Cast(alarm)));

        t.Problems.Should().BeEmpty();
        t.Alice.Zones.Battlefield.GetCards().Count(c => c is Permanent { IsToken: true }).Should().Be(8);
        OrderPrompts(t).Should().BeEmpty();
    }

    // ---- draws -------------------------------------------------------------

    // Two dredge cards both apply to a draw. Each asks its owner, so the owner
    // chooses which one replaces it (CR 616.1): decline one, take the other.
    [Fact]
    public async Task Draw_WithTwoReplacements_ThePlayerDrawingChoosesWhichApplies()
    {
        var t = LiveTable.Create(
            new Seat(),
            new Seat(Graveyard: ["Stinkweed Imp", "Stinkweed Imp"]));
        var imps = t.Bob.Zones.Graveyard.GetCards().Where(c => c.Name == "Stinkweed Imp").ToList();
        var asked = 0;
        t.Observe = p => { if (p.YesNoView is not null) t.YesNoAnswer = ++asked == 2; };

        await t.RunAsync(_ => null, maxTurns: 2);

        t.Problems.Should().BeEmpty();
        asked.Should().Be(2);
        imps.Count(c => c.Zone == ZoneType.Hand).Should().Be(1);
        imps.Count(c => c.Zone == ZoneType.Graveyard).Should().Be(1);
    }

    // ---- zone changes ------------------------------------------------------

    // Both exile the card instead; only Dauthi Voidwalker's leaves it a void
    // counter, so the card's owner chooses.
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task ZoneChange_TheCardsOwnerChoosesBetweenTwoExileReplacements(int answer, bool voidCounter)
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain", "Dauthi Voidwalker"]),
            new Seat(Battlefield: ["Grizzly Bears", "Rest in Peace"]));
        var bolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        var bears = t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears");
        t.PreferTargets.Add(bears.InstanceId);
        t.ModeAnswer = answer;

        await t.RunAsync(t.InMain(() => LiveTable.Cast(bolt)));

        t.Problems.Should().BeEmpty();
        // Bolt itself goes to Alice's graveyard under Rest in Peace only.
        var order = t.Prompts.Where(p => p.ModeOptions?.Any(o => o.Text.Contains("Grizzly Bears")) == true)
            .Should().ContainSingle().Subject;
        order.PlayerId.Should().Be(t.Bob.Id);
        order.ModeOptions!.Select(o => o.Text).Should().Equal(
            "Rest in Peace: Grizzly Bears goes to exile",
            "Dauthi Voidwalker: Grizzly Bears goes to exile (with a void counter)");
        bears.Zone.Should().Be(ZoneType.Exile);
        ((Card)bears).HasVoidCounter.Should().Be(voidCounter);
    }

    [Theory]
    [InlineData(RestInPeace, false, 0)]
    [InlineData(RestInPeace, false, 1)]
    [InlineData(RestInPeace, true, 0)]
    [InlineData(RestInPeace, true, 1)]
    [InlineData(Leyline, false, 0)]
    [InlineData(Leyline, false, 1)]
    [InlineData(Leyline, true, 0)]
    [InlineData(Leyline, true, 1)]
    [InlineData(RestInPeace, false, null)]
    [InlineData(RestInPeace, true, null)]
    [InlineData(Leyline, false, null)]
    [InlineData(Leyline, true, null)]
    public async Task DeathReplacement_TheVictimControllerChoosesTheExileRider(
        string graveyardHate, bool reverseRegistration, int? scriptedAnswer)
    {
        using var game = new TestGame(carol: new());
        if (reverseRegistration) game.Place(game.Carol, graveyardHate);
        game.Place(game.Alice, Kalitas);
        if (!reverseRegistration) game.Place(game.Carol, graveyardHate);
        var victim = game.Place(game.Bob, Bears);
        if (scriptedAnswer is { } index) game.Script(game.Bob).QueueReplacementOrder(index);
        else game.SetAgent(game.Bob, new BotPlayerAgent(game.Bob, new BotConfig("Default")));
        var log = WatchDecisions(game);
        var moves = game.Record<CardMovedEvent>();

        await CastAndResolve(game, "Lightning Bolt", "R", victim);

        var receipt = ReplacementReceipts(log).Should().ContainSingle().Subject;
        var order = receipt.Decision.Should().BeOfType<ChooseOption>().Subject;
        order.For.Should().BeSameAs(game.Bob);
        order.Options.Should().Equal(ExileLabel(graveyardHate, victim), KalitasLabel(game, victim));
        var pick = SelectedIndex(receipt);
        if (scriptedAnswer is { } answer) pick.Should().Be(answer);
        var zombies = order.Options[pick] == KalitasLabel(game, victim) ? 1 : 0;
        CheckExile(game, moves, victim, zombies);
    }

    // CR 400.3, 616.1. Leyline checks the destination graveyard. Kalitas and
    // the replacement order both see Bob as the creature's controller.
    [Theory]
    [InlineData(false, 0, 1)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 1, 1)]
    public async Task StolenCreature_LeylineWatchesTheOwnersGraveyard(
        bool aliceControlsLeyline, int pick, int zombies)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, Kalitas);
        game.Place(aliceControlsLeyline ? game.Alice : game.Carol, Leyline);
        var victim = game.Place(game.Carol, Bears);
        victim.ChangeController(game.Bob);
        game.Script(game.Bob).QueueReplacementOrder(pick);
        var log = WatchDecisions(game);
        var moves = game.Record<CardMovedEvent>();

        await CastAndResolve(game, "Lightning Bolt", "R", victim);

        var orders = ReplacementReceipts(log);
        if (aliceControlsLeyline)
        {
            var receipt = orders.Should().ContainSingle().Subject;
            var order = receipt.Decision.Should().BeOfType<ChooseOption>().Subject;
            order.For.Should().BeSameAs(game.Bob);
            order.Options.Should().Equal(ExileLabel(Leyline, victim), KalitasLabel(game, victim));
            SelectedIndex(receipt).Should().Be(pick);
        }
        else orders.Should().BeEmpty();
        CheckExile(game, moves, victim, zombies);
    }

    // CR 614.5, 616.1f. All three outcomes differ. Once the move is to exile,
    // the other two effects have no graveyard move left to replace.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public async Task ThreeExileReplacements_OnlyTheSelectedEffectApplies(bool reverseRegistration, int pick)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, reverseRegistration ? Dauthi : Kalitas);
        game.Place(game.Carol, RestInPeace);
        game.Place(game.Alice, reverseRegistration ? Kalitas : Dauthi);
        var victim = game.Place(game.Bob, Bears);
        game.Script(game.Bob).QueueReplacementOrder(pick);
        var log = WatchDecisions(game);
        var moves = game.Record<CardMovedEvent>();

        await CastAndResolve(game, "Lightning Bolt", "R", victim);

        var receipt = ReplacementReceipts(log).Should().ContainSingle().Subject;
        var order = receipt.Decision.Should().BeOfType<ChooseOption>().Subject;
        order.For.Should().BeSameAs(game.Bob);
        var voidLabel = ExileLabel(Dauthi, victim) + " (with a void counter)";
        var zombieLabel = KalitasLabel(game, victim);
        order.Options.Should().BeEquivalentTo(new[] { ExileLabel(RestInPeace, victim), voidLabel, zombieLabel });
        var chosen = SelectedIndex(receipt);
        chosen.Should().Be(pick);
        CheckExile(game, moves, victim, order.Options[chosen] == zombieLabel ? 1 : 0);
        victim.HasVoidCounter.Should().Be(order.Options[chosen] == voidLabel);
    }

    [Fact]
    public async Task EquivalentPlainExiles_ResolveWithoutAnOrderPrompt()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, Leyline);
        game.Place(game.Carol, RestInPeace);
        var victim = game.Place(game.Bob, Bears);
        var log = WatchDecisions(game);
        var moves = game.Record<CardMovedEvent>();

        await CastAndResolve(game, "Lightning Bolt", "R", victim);

        ReplacementReceipts(log).Should().BeEmpty();
        CheckExile(game, moves, victim, zombies: 0);
    }

    [Fact]
    public async Task UnchosenOneShot_AppliesToTheNextEventOnly()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, Kalitas);
        var first = game.Place(game.Bob, Bears);
        var second = game.Place(game.Alice, Bears);
        var third = game.Place(game.Alice, Bears);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.FromZone == ZoneType.Battlefield && intent.ToZone == ZoneType.Graveyard
                && (intent.Card == first || intent.Card == second || intent.Card == third),
            (intent, _) => intent with { ToZone = ZoneType.Exile }, oneShot: true, tag: "Next death"));
        game.Script(game.Bob).QueueReplacementOrder(1);
        var log = WatchDecisions(game);
        var moves = game.Record<CardMovedEvent>();

        await CastAndResolve(game, "Lightning Bolt", "R", first);
        var receipt = ReplacementReceipts(log).Should().ContainSingle().Subject;
        var order = receipt.Decision.Should().BeOfType<ChooseOption>().Subject;
        order.Options.Should().Equal(ExileLabel("Next death", first), KalitasLabel(game, first));
        order.Options[SelectedIndex(receipt)].Should().Be(KalitasLabel(game, first));
        CheckExile(game, moves, first, zombies: 1);

        await CastAndResolve(game, "Lightning Bolt", "R", second);
        await CastAndResolve(game, "Lightning Bolt", "R", third);

        DepartureOf(moves, second).ToZone.Should().Be(ZoneType.Exile);
        DepartureOf(moves, third).ToZone.Should().Be(ZoneType.Graveyard);
        ReplacementReceipts(log).Should().ContainSingle();
        ZombiesOf(game.Alice).Should().ContainSingle();
    }

    // CR 101.4, 616.1. The owners and controllers are in opposite APNAP
    // orders. Both choices happen while all the departing creatures are still there.
    [Fact]
    public async Task SimultaneousDepartures_AskTheAffectedControllersInApnapOrder()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, Kalitas);
        game.Place(game.Carol, RestInPeace);
        var controlledByCarol = game.Place(game.Bob, "Runeclaw Bear");
        var controlledByBob = game.Place(game.Carol, Bears);
        controlledByCarol.ChangeController(game.Carol);
        controlledByBob.ChangeController(game.Bob);
        game.Script(game.Bob).QueueReplacementOrder(1);
        game.Script(game.Carol).QueueReplacementOrder(0);
        var log = WatchDecisions(game);
        var moves = game.Record<CardMovedEvent>();
        var boardAtChoices = new List<(int Departures, int Zombies)>();
        game.Services.Decisions.Decided += receipt =>
        {
            if (receipt.Decision.Context.Reason == DecisionReason.ReplacementOrder)
                boardAtChoices.Add((moves.Count(move => move.FromZone == ZoneType.Battlefield), ZombiesOf(game.Alice).Count()));
        };

        await CastAndResolve(game, "Day of Judgment", "2WW");

        var orders = ReplacementReceipts(log);
        orders.Select(r => r.Decision.For).Should().Equal(game.Bob, game.Carol);
        boardAtChoices.Should().Equal((0, 0), (0, 0));
        ((ChooseOption)orders[0].Decision).Options[SelectedIndex(orders[0])].Should()
            .Be(KalitasLabel(game, controlledByBob));
        ((ChooseOption)orders[1].Decision).Options[SelectedIndex(orders[1])].Should()
            .Be(ExileLabel(RestInPeace, controlledByCarol));
        CheckExile(game, moves, controlledByBob, zombies: 1);
        DepartureOf(moves, controlledByCarol).ToZone.Should().Be(ZoneType.Exile);
    }

    // CR 616.1, 903.9a. Bob orders the replacement while the commander is on
    // the battlefield. Carol's later SBA choice uses the zone it actually reached.
    [Theory]
    [InlineData(true, true, ZoneType.Command)]
    [InlineData(true, false, ZoneType.Exile)]
    [InlineData(false, true, ZoneType.Command)]
    public async Task StolenCommander_OwnerChoosesAfterItsActualArrival(
        bool replaced, bool returnToCommand, ZoneType finalZone)
    {
        using var game = new TestGame(
            new(Commanders: [Kalitas]), new(Commanders: [Dauthi]),
            new(Commanders: ["Isamaru, Hound of Konda"]), format: GameFormat.Commander);
        var victim = game.Place(game.Carol, game.CommandersOf(game.Carol).Single());
        victim.ChangeController(game.Bob);
        if (replaced)
        {
            game.Place(game.Alice, game.CommandersOf(game.Alice).Single());
            game.Place(game.Carol, RestInPeace);
            game.Script(game.Bob).QueueReplacementOrder(1);
        }
        game.Script(game.Carol).QueueYesNo(returnToCommand);
        var log = WatchDecisions(game);
        var moves = game.Record<CardMovedEvent>();
        var triggers = game.Record<TriggeredAbilityTriggeredEvent>();
        var watcher = game.Place(game.Bob, "Zulaport Cutthroat");
        var arrival = replaced ? ZoneType.Exile : ZoneType.Graveyard;
        var question = CommandZoneReturn.QuestionFrom(victim.Name, arrival);
        var boardAtChoice = new List<(ZoneType Zone, int Arrivals, int DiesTriggers)>();
        game.Services.Decisions.Decided += receipt =>
        {
            if (receipt.Decision.Context.Prompt != question) return;
            boardAtChoice.Add((victim.Zone,
                moves.Count(move => move.Card == victim && move.ToZone == arrival),
                triggers.Count(e => e.Ability.Source == watcher)));
        };

        await CastAndResolve(game, "Fatal Push", "B", victim);

        var ownerReceipt = log.Entries.Should().ContainSingle(r => r.Decision is YesNo
            && r.Decision.Context.SourceName == victim.Name).Subject;
        ownerReceipt.Decision.Should().BeOfType<YesNo>().Which.For.Should().BeSameAs(game.Carol);
        ownerReceipt.Decision.Context.Prompt.Should().Be(question);
        ownerReceipt.Answer.Should().Be(returnToCommand);
        boardAtChoice.Should().Equal((arrival, 1, replaced ? 0 : 1));
        var orders = ReplacementReceipts(log);
        if (replaced)
        {
            var receipt = orders.Should().ContainSingle().Subject;
            var order = receipt.Decision.Should().BeOfType<ChooseOption>().Subject;
            order.For.Should().BeSameAs(game.Bob);
            order.Options[SelectedIndex(receipt)].Should().Be(KalitasLabel(game, victim));
            receipt.Sequence.Should().BeLessThan(ownerReceipt.Sequence);
        }
        else orders.Should().BeEmpty();
        moves.Where(move => move.Card == victim).Select(move => move.ToZone)
            .Should().Equal(returnToCommand ? [arrival, ZoneType.Command] : new[] { arrival });
        victim.Zone.Should().Be(finalZone);
        ZombiesOf(game.Alice).Should().HaveCount(replaced ? 1 : 0);
        CheckDeathLedger(game, replaced ? 0 : 1);
    }

    // Grafdigger's Cage says the card can't enter, so Containment Priest has no
    // entry to replace, whichever was registered first (CR 614.17).
    [Fact]
    public async Task ZoneChange_ACantEnterComesBeforeAnExileInstead()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Persist"], Battlefield: ["Swamp", "Swamp"], Graveyard: ["Grizzly Bears"]),
            new Seat(Battlefield: ["Containment Priest", "Grafdigger's Cage"]));
        var persist = t.In(t.Alice, ZoneType.Hand, "Persist");
        var bears = t.In(t.Alice, ZoneType.Graveyard, "Grizzly Bears");
        t.PreferTargets.Add(bears.InstanceId);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(persist)));

        t.Problems.Should().BeEmpty();
        persist.Zone.Should().Be(ZoneType.Graveyard, "it resolved");
        bears.Zone.Should().Be(ZoneType.Graveyard);
        OrderPrompts(t).Should().BeEmpty();
    }

    private static Func<PromptDto, Majik.Core.Api.Commands.GameCommand?> Activate(LiveTable t, ICard source)
    {
        var sent = false;
        return p =>
        {
            if (sent || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            var ability = p.LegalActions?.ActivatableAbilities?
                .FirstOrDefault(a => a.PermanentInstanceId == source.InstanceId && a.Kind == "Activated");
            if (ability is null) return null;
            sent = true;
            return new Majik.Core.Api.Commands.ActivateAbilityCommand(source.InstanceId, ability.AbilityId);
        };
    }

    private static List<PromptDto> OrderPrompts(LiveTable t)
    {
        lock (t.Prompts)
            return t.Prompts.Where(p => p.ModeOptions is { Count: > 0 } m && m.All(o => o.Text.Contains(": ")))
                .ToList();
    }

    private static async Task CastAndResolve(TestGame game, string spell, string mana, params object[] targets)
    {
        var card = game.Place(game.Alice, spell, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, card, targets)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static DecisionLog WatchDecisions(TestGame game)
    {
        var log = new DecisionLog();
        log.Attach(game.Game);
        return log;
    }

    private static List<DecisionLogEntry> ReplacementReceipts(DecisionLog log) =>
        log.Entries.Where(r => r.Decision.Context.Reason == DecisionReason.ReplacementOrder).ToList();

    private static int SelectedIndex(DecisionLogEntry receipt)
    {
        receipt.Origin.Should().Be(AnswerOrigin.Decider);
        return receipt.Answer.Should().BeAssignableTo<IReadOnlyList<int>>().Subject
            .Should().ContainSingle().Subject;
    }

    private static string ExileLabel(string replacement, ICard victim) =>
        $"{replacement}: {victim.Name} goes to exile";

    private static string KalitasLabel(TestGame game, ICard victim) =>
        $"{ExileLabel(Kalitas, victim)} ({game.Alice.Name} creates a 2/2 black Zombie token)";

    private static IEnumerable<Permanent> ZombiesOf(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(card => card.IsToken && card.HasSubtype(CardSubtype.Zombie));

    private static CardMovedEvent DepartureOf(IEnumerable<CardMovedEvent> moves, ICard victim) =>
        moves.Should().ContainSingle(move => move.Card == victim && move.FromZone == ZoneType.Battlefield).Subject;

    private static void CheckExile(TestGame game, IEnumerable<CardMovedEvent> moves, ICard victim, int zombies)
    {
        victim.Zone.Should().Be(ZoneType.Exile);
        victim.Owner!.Zones.Exile.GetCards().Should().Contain(victim);
        var move = moves.Should().ContainSingle(move => move.Card == victim).Subject;
        move.FromZone.Should().Be(ZoneType.Battlefield);
        move.ToZone.Should().Be(ZoneType.Exile);
        ZombiesOf(game.Alice).Should().HaveCount(zombies)
            .And.NotContain(token => token.Owner != game.Alice || token.Controller != game.Alice);
        ZombiesOf(game.Bob).Concat(ZombiesOf(game.Carol)).Should().BeEmpty();
        CheckDeathLedger(game, 0);
    }

    private static void CheckDeathLedger(TestGame game, int bobDeaths)
    {
        var ledger = game.Services.TurnState;
        ledger.CreaturesDiedThisTurn.Should().Be(bobDeaths);
        ledger.CreaturesDiedByController(game.Alice).Should().Be(0);
        ledger.CreaturesDiedByController(game.Bob).Should().Be(bobDeaths);
        ledger.CreaturesDiedByController(game.Carol).Should().Be(0);
    }
}
