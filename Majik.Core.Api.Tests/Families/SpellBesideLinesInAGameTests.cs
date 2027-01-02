using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A spell paragraph read beside the card's other lines (<see cref="SpellLineFamily"/>): every printed line of each
/// such card has its effect in a player's game, one that refuses unproved cards. The cards are the ones the removal,
/// graveyard, token, counter and any-target damage families read that print more than that line and that a player can play, so a new one is played without a new
/// test. A line this class does not know how to play fails, so a card with more text cannot pass unnoticed. A card whose
/// paragraphs make one spell is played whole by <see cref="SpellParagraphsInAGameTests"/>.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class SpellBesideLinesInAGameTests
{
    [GeneratedRegex(@"\A(?:Basic land)?[Cc]ycling (?<cost>(\{[^}]+\})+)")]
    private static partial Regex Cycling();

    [GeneratedRegex(@"\AConvoke\b")]
    private static partial Regex Convoke();

    [GeneratedRegex(@"\AReinforce (?<count>\d+)—(?<cost>(\{[^}]+\})+)")]
    private static partial Regex Reinforce();

    [GeneratedRegex(@"\AIf you control a (?<land>\w+), you may pay (?<life>\d+) life rather than pay this spell's mana cost\.")]
    private static partial Regex PayLife();

    [GeneratedRegex(@"\AFlashback (?<cost>(\{[^}]+\})+)")]
    private static partial Regex Flashback();

    [GeneratedRegex(@"\AHarmonize (?<cost>(\{[^}]+\})+)")]
    private static partial Regex Harmonize();

    [GeneratedRegex(@"\AThis spell costs \{(?<less>\d+)\} less to cast if you control a (?<type>\w+)\.\z")]
    private static partial Regex CostsLess();

    private static readonly string[] FamilyNames =
    [
        TargetedRemovalSpellFamily.FamilyName, GraveyardReturnSpellFamily.FamilyName, FixedCreatureTokenSpellFamily.FamilyName,
        PutCountersSpellFamily.FamilyName, "damage-to-any-target", InstructionSpellFamily.FamilyName,
    ];

    public static TheoryData<string, int> Cards()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in Names())
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }
        return data;
    }

    private static IEnumerable<string> Names() =>
        FamilyNames.SelectMany(f => FamilyRegistry.LineFamily(f).PlayedCards()).Distinct()
            // Every clause of a flashback card is played from hand and graveyard by FlashbackCardsInAGameTests.
            .Where(name => !Lines(name).Any(line => line.Text.StartsWith("Flashback", StringComparison.Ordinal)))
            // The suspend games play both lines with a tax on the spell cast from exile (CR 702.62a).
            .Where(name => !SuspendDefinitionsInAGameTests.Selects(EmbeddedCardRepository.Shared.GetByName(name)!))
            .Where(name => Lines(name).Count > 1 && Proved(name) && IsDefinedOnOneFace(name)
                && !SpellParagraphsInAGameTests.PlaysWhole(name)).Order(StringComparer.Ordinal);

    // A hand-written card and a card of two faces have games of their own.
    private static bool IsDefinedOnOneFace(string name) => NamedCardFactory.DefinitionOf(name) is { Faces.Count: 1 };

    // A card whose record proves every line is one a player's game deals (#4884).
    private static bool Proved(string name) =>
        CardRecords.All.TryGetValue(name, out var record) && record.Lines.Count > 0 && record.Lines.All(line => line.IsProved);

    private static IReadOnlyList<PrintedLine> Lines(string name) =>
        [.. PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!).Where(l => l.Number > 0)];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryPrintedLineHasItsEffect(string name, int seats)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var lines = Lines(name);
        var selfCycle = lines.Any(line => line.Text.StartsWith(SelfCyclingInAGameTests.Head + ", ", StringComparison.Ordinal));
        foreach (var line in lines)
        {
            // CR 101.2: ThisSpellCannotBeCounteredInAGameTests counters the card every way.
            if (UncounterableSibling.Is(row, line)) continue;
            // CR 702.33a: the kicked paragraph's game casts the card both ways and pays the kicker.
            if (FamilyRegistry.Reader<KickerKeywordFamily>().Read(row, line) is not null) continue;
            else if (OptionalCastPriceInAGameTests.PlaysPrice(row, line))
                await OptionalCastPriceInAGameTests.PlayBuyback(name, seats, playersGame: true);
            else if (AlternativeCastPriceInAGameTests.PlaysPrice(row, line))
                await AlternativeCastPriceInAGameTests.Play(name, seats, playersGame: true);
            else if (DiscardCastLineGames.IsIndependentPrice(row, line))
            {
                using var floor = TestGame.AtLeastSeats(seats);
                await DiscardCastLineGames.LineGame.Play(name, []);
            }
            else if (StormKeywordProofTests.ReadsStorm(row, line))
                await StormKeywordProofTests.PlayAtSeats(name, seats);
            else if (CascadeKeywordProofTests.ReadsCascade(row, line))
                await CascadeKeywordProofTests.PlayAtSeats(name, seats);
            else if (ReboundKeywordProofTests.ReadsRebound(row, line))
                await ReboundKeywordProofTests.PlayAtSeats(name, seats);
            else if (FamilyRegistry.Reader<DevoidFamily>().Read(row, line) is not null)
                await DevoidInAGameTests.PlayAtSeats(name, seats);
            else if (FamilyRegistry.Reader<ChangelingFamily>().Read(row, line) is not null)
            {
                using var floor = TestGame.AtLeastSeats(seats);
                await ChangelingInAGameTests.Plays(name, NodePilot.Variant.Plain);
            }
            else if (DemonstrateInAGameTests.ReadsDemonstrate(row, line))
                await DemonstrateInAGameTests.PlayBothCopies(name, seats);
            else if (Cycling().Match(line.Text) is { Success: true } cycling)
            {
                // The trigger's game also resolves and checks this activation.
                if (!selfCycle) await Cycles(name, cycling.Groups["cost"].Value, seats);
            }
            else if (line.Text.StartsWith(SelfCyclingInAGameTests.Head + ", ", StringComparison.Ordinal))
                await CycleTrigger(name, line.Text, seats);
            else if (line.Text.StartsWith("Wizardcycling {2}", StringComparison.Ordinal)) await Wizardcycles(name, seats);
            else if (Convoke().IsMatch(line.Text) && RowLine(row) is { } convoked) await RowConvokes(row, convoked, seats);
            else if (Convoke().IsMatch(line.Text)) await Convokes(row, seats);
            else if (FamilyRegistry.Reader<ConvokeKeywordFamily>().Read(row, line) is not null)
            {
                using var floor = TestGame.AtLeastSeats(seats);
                await ConvokeProofTests.CastByName(name, NodePilot.Variant.Plain);
            }
            else if (Flashback().Match(line.Text) is { Success: true } back && RowLine(row) is { } again)
                await RowFromGraveyard(row, again, back.Groups["cost"].Value, seats);
            else if (Harmonize().Match(line.Text) is { Success: true } sung && RowLine(row) is { } heard)
                await RowFromGraveyard(row, heard, sung.Groups["cost"].Value, seats);
            else if (new InstructionSpellFamily().Read(row, line.Text) is { } said)
                await SpellRowGame.For(InstructionSpellFamily.PartitionOf(said)).PlayCard(name, NodePilot.Variant.Plain, seats);
            else if (Reinforce().Match(line.Text) is { Success: true } reinforce)
                await Reinforces(name, int.Parse(reinforce.Groups["count"].Value, System.Globalization.CultureInfo.InvariantCulture),
                    reinforce.Groups["cost"].Value, seats);
            else if (FamilyRegistry.Reader<ZoneKeywordFamily>().ReadKeywords(row, line.Text) is { } keywords)
            {
                using var floor = TestGame.AtLeastSeats(seats);
                foreach (var keyword in keywords) await ZoneKeywordLinesInAGameTests.Play(row, keyword);
            }
            else if (PayLife().Match(line.Text) is { Success: true } pay)
                await PaysLife(row, pay.Groups["land"].Value, int.Parse(pay.Groups["life"].Value, System.Globalization.CultureInfo.InvariantCulture), seats);
            // Every game here pays the printed cost; what lowers it is played by SelfCostReductionLinesInAGameTests.
            else if (new SelfCostReductionFamily().Read(row, line.Text) is not null) continue;
            else if (OwnSpellCostInAGameTests.PlaysCost(row, line))
            {
                using var floor = TestGame.AtLeastSeats(seats);
                await OwnSpellCostInAGameTests.LineGame.Play(name, []);
            }
            else if (line.Text == "Create a Clue token.") await CreatesAClue(row, seats);
            else if (FamilyRegistry.Reader<PrintedSacrificeCostFamily>().Read(row, line) is not null)
            {
                using var floor = TestGame.AtLeastSeats(seats);
                await PrintedSacrificeProofTests.PlayByName(name);
            }
            else if (FamilyRegistry.Reader<PricedGraveyardCastFamily>().Read(row, line) is not null)
            {
                using var floor = NodePilot.Table.SeatAtLeast(seats);
                await GraveyardPriceLineGames.Play(name);
            }
            else if (FamilyRegistry.Reader<EscapeKeywordFamily>().Read(row, line) is not null)
            {
                using var floor = TestGame.AtLeastSeats(seats);
                await EscapeKeywordGames.LineGame.Play(name, []);
            }
            else if (new TargetedRemovalSpellFamily().Read(row, line.Text) is { } removal) await Removes(row, removal, seats);
            else if (DamageToAnyTargetLinesInAGameTests.Family.Read(row, line) is { } damage)
                await Damages(row, damage, seats);
            else if (new GraveyardReturnSpellFamily().Read(row, line.Text) is { } returned) await Returns(row, returned, seats);
            else if (Harmonize().Match(line.Text) is { Success: true } harmonize) await Harmonizes(row, harmonize.Groups["cost"].Value, seats);
            else if (CostsLess().Match(line.Text) is { Success: true } less)
                await CostsLessWith(row, less.Groups["type"].Value, int.Parse(less.Groups["less"].Value, System.Globalization.CultureInfo.InvariantCulture), seats);
            else if (ZoneAbilityFamily.HandDiscardFrame(line.Text) is not null
                || PrintedZoneAbilityLinesInAGameTests.GeneratedGraveyardReturn(row, line))
                await PrintedZoneAbilityLinesInAGameTests.PlayLineAtSeats(row, line, seats);
            else if (PutCountersSpellInAGameTests.Family.Read(row, line.RecordText) is not null)
                await PutCountersSpellInAGameTests.PutsCounters(name, seats);
            else if (Spoken(row, line.Text) is not null) await CastsFromHand(row, line.Text, seats);
            else throw new InvalidOperationException($"{name} prints a line with no game here: {line.Text}");
        }
    }

    // Built from its text, so no definition puts it in the sweep above. CR 608.2c, 701.25a: the creature returns, then its
    // caster surveils one.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UnexplainedDisappearance_ReturnsThenSurveils(int seats)
    {
        const string name = "Unexplained Disappearance";
        using var game = PlayersGame(seats, name, "Forest", "Island");
        var you = game.Alice;
        game.SetTurn(you);
        var card = you.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == name);
        game.Place(you, card, ZoneType.Hand);
        var creature = (Card)game.Place(game.Players[^1], "Grizzly Bears");
        var top = you.Zones.Library.GetCards().Take(1).ToList();
        var returnedAtSurveil = new List<ZoneType>();
        game.Services.EventBus.Subscribe<Majik.Core.Events.KeywordActionEvent>(_ => returnedAtSurveil.Add(creature.Zone));
        game.Script(you).QueueSurveilDecision(new Majik.Core.Keywords.SurveilAction.SurveilDecision(top, []));
        game.AddMana(you, SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));

        (await game.CastAsync(you, card, creature)).Should().BeTrue($"{name} is cast");
        await game.ResolveAsync();

        creature.Zone.Should().Be(ZoneType.Hand);
        top[0].Zone.Should().Be(ZoneType.Graveyard);
        returnedAtSurveil.Should().Equal(ZoneType.Hand);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static Func<TestGame, IReadOnlyList<Player>, Player, BoardSpellGame.Board>? RowLine(CardEntity row) =>
        Lines(row.Name).Select(line => BoardSpellGame.Of(row, line.Text)).FirstOrDefault(arrange => arrange is not null);

    // CR 702.51a: a creature of one of the cost's colours is tapped for that pip and mana pays the rest.
    private static async Task RowConvokes(
        CardEntity row, Func<TestGame, IReadOnlyList<Player>, Player, BoardSpellGame.Board> arrange, int seats)
    {
        using var game = PlayersGame(seats, row.Name, "Forest", "Forest", "Forest", "Forest");
        var you = game.Alice;
        game.SetTurn(you);
        var card = you.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == row.Name);
        // Out of the library before the board counts it.
        game.Place(you, card, ZoneType.Exile);
        var board = arrange(game, [you], game.Players[^1]);
        game.Place(you, card, ZoneType.Hand);
        var mana = SpellLines.Mana(row.ManaCost);
        var xPips = mana.Count(symbol => symbol == 'X');
        if (xPips > 0)
        {
            mana = new string('C', xPips * BoardSpellGame.X) + mana.Replace("X", "", StringComparison.Ordinal);
            game.Script(you).QueueX(BoardSpellGame.X);
        }
        var (pip, helper) = mana.Contains('W') ? ('W', "Soul Warden") : mana.Contains('U') ? ('U', "Merfolk of the Pearl Trident")
            : mana.Contains('B') ? ('B', "Walking Corpse") : mana.Contains('R') ? ('R', "Goblin Piker") : ('G', "Grizzly Bears");
        var creature = (Permanent)game.Place(you, helper);
        game.AddMana(you, mana.Remove(mana.IndexOf(pip), 1));
        if (board.Chosen.Count > 0) game.Script(you).QueueTargets(board.Chosen);
        (await game.ActAsync(you, new PriorityAction.CastSpell(
            card, [], AdditionalCosts: [new ConvokeAdditionalCost(card, [creature])]))).Should().BeTrue($"{row.Name} is cast");
        creature.IsTapped.Should().BeTrue("it convoked");
        you.ManaPool.IsEmpty.Should().BeTrue("mana paid the rest");
        await game.ResolveAsync();
        await board.Then();

        board.Observe().Should().Be(board.ExpectedResult(), $"{row.Name} is convoked");
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 702.34a, 702.180a: cast from the graveyard for that cost, it does what its paragraph says and is exiled.
    private static async Task RowFromGraveyard(
        CardEntity row, Func<TestGame, IReadOnlyList<Player>, Player, BoardSpellGame.Board> arrange, string cost, int seats)
    {
        using var game = PlayersGame(seats, row.Name, "Forest", "Forest", "Forest", "Forest");
        var you = game.Alice;
        game.SetTurn(you);
        var card = you.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == row.Name);
        game.Place(you, card, ZoneType.Graveyard);
        var board = arrange(game, [you], game.Players[^1]);
        ScenarioKit.SupplyPrintedCastCosts(game, you, row);
        FundGraveyardCast(game, you, cost);
        CastOption way;
        using (game.Game.EnterScope())
            way = CastOptions.Candidates(you, game.Context()).Single(o => ReferenceEquals(o.Card, card) && o.Alternative is not null);
        if (board.Chosen.Count > 0) game.Script(you).QueueTargets(board.Chosen);
        (await game.ActAsync(you, new PriorityAction.CastSpell(
            card, [], AlternativeCost: way.Alternative, AdditionalCosts: way.Additional))).Should().BeTrue($"{row.Name} is cast");
        await game.ResolveAsync();
        await board.Then();

        board.Observe().Should().Be(board.ExpectedResult(), $"{row.Name} is cast from the graveyard");
        card.Zone.Should().Be(ZoneType.Exile);
    }

    private static void FundGraveyardCast(TestGame game, Player you, string cost)
    {
        if (cost.Contains("{X}", StringComparison.Ordinal))
        {
            game.Script(you).QueueX(BoardSpellGame.X);
            cost = cost.Replace("{X}", $"{{{BoardSpellGame.X}}}", StringComparison.Ordinal);
        }
        game.AddMana(you, SpellLines.Mana(cost));
    }

    private static TestGame PlayersGame(int seats, params string[] deck) =>
        new(alice: new(Deck: deck), carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null, playersGame: true);

    // Every seat's permanents are offered, the pick is the last seat's where one of theirs is named, and nothing else moves.
    private static async Task Removes(CardEntity row, LineReading reading, int seats)
    {
        using var game = PlayersGame(seats, row.Name);
        var you = game.Alice;
        var foe = game.Players[^1];
        var card = you.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == row.Name);
        game.Place(you, card, ZoneType.Hand);
        game.SetTurn(you);
        await TargetedRemovalSpellGame.Board(game, you, LineText.IsA(row, "Instant"));
        var payment = ScenarioKit.SupplyPrintedCastCosts(game, you, row);
        var words = TargetedRemovalSpellGame.Parts(reading).Words;
        var named = TargetedRemovalSpellGame.Named(game, you, words);
        // The attack comes from one seat: what only an attacker is may be no one else's.
        var picked = named.LastOrDefault(p => ReferenceEquals(p.Controller, foe)) ?? TargetedRemovalSpellGame.Pick(named, you);
        List<Permanent> targets = [picked, .. named.Where(p => p != picked).Take(TargetedRemovalSpellGame.Picks(words) - 1)];
        var others = game.Players.SelectMany(p => p.Zones.Battlefield.GetCards().OfType<Permanent>())
            .Where(p => !targets.Contains(p)).ToList();
        TargetedRemovalSpellGame.Pay(game, you, row, words, targets.Count, fullPool: named.Count);
        game.Script(you).QueueTargets([.. targets]);

        (await game.CastAsync(you, card)).Should().BeTrue($"{row.Name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        game.Script(you).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.OfType<Permanent>()
            .Select(p => p.InstanceId).Should().BeEquivalentTo(named.Select(p => p.InstanceId));
        await game.ResolveAsync();

        foreach (var target in targets)
            ((Card)target).Zone.Should().Be(TargetedRemovalSpellFamily.PartitionOf(reading) == TargetedRemovalSpellFamily.Exiles
                ? ZoneType.Exile : ZoneType.Graveyard);
        if (payment is not null) payment.Zone.Should().Be(ZoneType.Graveyard);
        others.Where(p => p != payment && p.Zone != ZoneType.Battlefield).Should().OnlyContain(p => p.HasSubtype(CardSubtype.Aura));
        card.Zone.Should().Be(ReboundKeywordProofTests.HandCastDestination(row));
    }

    private static async Task Damages(CardEntity row, LineReading reading, int seats)
    {
        using var game = PlayersGame(seats, row.Name);
        var foe = game.Players[^1];
        var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == row.Name);
        game.Place(game.Alice, card, ZoneType.Hand);
        var payment = ScenarioKit.SupplyPrintedCastCosts(game, game.Alice, row);
        game.AddMana(game.Alice, SpellLines.Mana(row.ManaCost));
        (await game.CastAsync(game.Alice, card, foe)).Should().BeTrue();
        await game.ResolveAsync();
        var damage = int.Parse(reading.Parameters, System.Globalization.CultureInfo.InvariantCulture);
        foe.LifeTotal.Should().Be(20 - damage);
        if (payment is not null) payment.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 608.2b: of several targets, one that left is not returned and the others are.
    private static async Task Returns(CardEntity row, LineReading reading, int seats)
    {
        using var game = PlayersGame(seats, row.Name);
        var you = game.Alice;
        var card = you.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == row.Name);
        game.Place(you, card, ZoneType.Hand);
        game.SetTurn(you);
        ScenarioKit.SupplyPrintedCastCosts(game, you, row);
        GraveyardReturnSpellGame.Stock(game);
        var (_, words) = GraveyardReturnSpellGame.Parts(reading);
        var named = GraveyardReturnSpellGame.Named(you, words);
        var picked = GraveyardReturnSpellGame.Pick(named, words);
        game.AddMana(you, SpellLines.Mana(row.ManaCost?.Replace("{X}", "", StringComparison.Ordinal)));
        GraveyardReturnSpellGame.FundX(game, you, words);
        game.Script(you).QueueTargets(picked.Cast<object>().ToList());

        (await game.CastAsync(you, card)).Should().BeTrue($"{row.Name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        game.Script(you).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.OfType<Card>().Should().BeEquivalentTo(named, "only its caster's graveyard is searched");
        if (picked.Count > 1)
        {
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(picked[0], ZoneType.Graveyard, ZoneType.Exile, you);
            picked[0].Zone.Should().Be(ZoneType.Exile);
            picked.RemoveAt(0);
        }
        var others = GraveyardReturnSpellGame.Others(game, picked);
        await game.ResolveAsync();

        GraveyardReturnSpellGame.Returned(picked, others, you, reading);
        card.Zone.Should().Be(ReboundKeywordProofTests.HandCastDestination(row));
    }

    private static async Task Cycles(string name, string cost, int seats)
    {
        using var game = PlayersGame(seats, name, "Forest");
        var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == name);
        game.Place(game.Alice, card, ZoneType.Hand);
        var cycling = card.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Subject;
        game.AddMana(game.Alice, SpellLines.Mana(cost));

        (await game.ActivateAsync(game.Alice, cycling)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be("Forest");
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static async Task CycleTrigger(string name, string text, int seats)
    {
        using var game = PlayersGame(seats, name, "Forest", "Forest");
        var you = game.Alice;
        var card = you.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == name);
        game.Place(you, card, ZoneType.Hand);
        await TriggeredLineGames.PlayCycling(game, you, game.Players[^1], TriggeredWords.Of(text), card);
    }

    // CR 702.29e: typecycling searches for a card of its type, so it takes the Wizard and leaves the other card.
    private static async Task Wizardcycles(string name, int seats)
    {
        using var game = PlayersGame(seats, name, "Forest", "Fugitive Wizard");
        var library = game.Alice.Zones.Library.GetCards().OfType<Card>().ToArray();
        var card = library.Single(c => c.Name == name);
        game.Place(game.Alice, card, ZoneType.Hand);
        var cycling = card.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Subject;
        game.AddMana(game.Alice, SpellLines.Mana("{2}"));
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single());

        (await game.ActivateAsync(game.Alice, cycling)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be("Fugitive Wizard");
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 702.77a: discarded for its reinforce cost, it puts that many +1/+1 counters on the target creature.
    private static async Task Reinforces(string name, int count, string cost, int seats)
    {
        using var game = PlayersGame(seats, name);
        var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(game.Alice, card, ZoneType.Hand);
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var reinforce = card.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Subject;
        game.AddMana(game.Alice, SpellLines.Mana(cost));
        game.Script(game.Alice).QueueTargets([creature]);

        (await game.ActivateAsync(game.Alice, reinforce)).Should().BeTrue();
        await game.ResolveAsync();

        creature.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(count);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 118.9: the life is paid in place of the mana, and the spell resolves.
    private static async Task PaysLife(CardEntity row, string land, int life, int seats)
    {
        using var game = PlayersGame(seats, row.Name);
        var you = game.Alice;
        game.SetTurn(you);
        var card = you.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(you, card, ZoneType.Hand);
        game.Place(you, land);
        var target = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        var before = you.LifeTotal;
        CastOption way;
        using (game.Game.EnterScope())
            way = CastOptions.Candidates(you, game.Context()).Single(o => ReferenceEquals(o.Card, card) && o.Alternative is not null);
        game.Script(you).QueueTargets([target]);

        (await game.ActAsync(you, new PriorityAction.CastSpell(
            card, [], AlternativeCost: way.Alternative, AdditionalCosts: way.Additional))).Should().BeTrue($"{row.Name} is cast");
        await game.ResolveAsync();

        you.LifeTotal.Should().Be(before - life);
        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static async Task CreatesAClue(CardEntity row, int seats)
    {
        using var game = PlayersGame(seats, row.Name);
        var you = game.Alice;
        game.SetTurn(you);
        var card = you.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(you, card, ZoneType.Hand);
        game.AddMana(you, SpellLines.Mana(row.ManaCost));

        var returned = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        (await game.CastAsync(you, card, returned)).Should()
            .BeTrue($"{row.Name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        await game.ResolveAsync();

        you.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(p => p.IsToken)
            .Which.HasSubtype(CardSubtype.Clue).Should().BeTrue();
    }

    // CR 608.2c: both paragraphs act, in printed order. CR 608.2b: with its only target illegal the spell does nothing at all,
    // and with none chosen it has no illegal target and does the rest.
    [Theory]
    [InlineData("legal", 2)]
    [InlineData("legal", 4)]
    [InlineData("illegal", 2)]
    [InlineData("illegal", 4)]
    [InlineData("none", 2)]
    [InlineData("none", 4)]
    public async Task TwoSpellParagraphs_ActInOrder_OrNotAtAllWhenTheOnlyTargetIsIllegal(string target, int seats)
    {
        const string name = "True Ancestry";
        using var game = PlayersGame(seats, name);
        var you = game.Alice;
        game.SetTurn(you);
        var card = you.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(you, card, ZoneType.Hand);
        game.AddMana(you, SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
        var bears = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var clueWhenReturned = new List<int>();
        int Clues() => you.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsToken && p.HasSubtype(CardSubtype.Clue));
        game.Services.EventBus.Subscribe<Majik.Core.Events.CardMovedEvent>(moved =>
        {
            if (ReferenceEquals(moved.Card, bears) && moved.ToZone == ZoneType.Hand) clueWhenReturned.Add(Clues());
        });
        game.Script(you).QueueTargets(target == "none" ? [] : [bears]);

        (await game.CastAsync(you, card)).Should().BeTrue();
        if (target == "illegal")
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(bears, ZoneType.Graveyard, ZoneType.Exile, you);
        await game.ResolveAsync();

        bears.Zone.Should().Be(target switch { "legal" => ZoneType.Hand, "illegal" => ZoneType.Exile, _ => ZoneType.Graveyard });
        Clues().Should().Be(target == "illegal" ? 0 : 1);
        clueWhenReturned.Should().Equal(target == "legal" ? [0] : []);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // What the paragraph says, as a target chosen before the cast and a check after the resolution; null for a line of another kind.
    private static Func<TestGame, (object? Target, Action Check)>? Spoken(CardEntity row, string text)
    {
        if (new FixedCreatureTokenSpellFamily().Read(row, text) is { } token
            && NamedCardFactory.DefinitionOf(row.Name)!.Faces[0].Spell is { Effect: EffectDef.CreateCreatureTokens made })
        {
            token.Should().NotBeNull();
            return game => (null, () => game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken)
                .Should().HaveCount(((QuantityDef.Fixed)made.Count).Value).And.OnlyContain(p =>
                    p.GetEffectivePower() == made.Power && p.GetEffectiveToughness() == made.Toughness));
        }
        if (FamilyRegistry.LineFamily("damage-to-any-target").ParametersOf(row, text) is { } amount)
            return game => (game.Players[^1], () => game.Players[^1].LifeTotal.Should().Be(
                20 - int.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));
        return null;
    }

    private static async Task CastsFromHand(CardEntity row, string text, int seats)
    {
        using var game = PlayersGame(seats, row.Name);
        var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(game.Alice, card, ZoneType.Hand);
        game.SetTurn(game.Alice);
        ScenarioKit.SupplyPrintedCastCosts(game, game.Alice, row);
        var (target, check) = Spoken(row, text)!(game);
        game.AddMana(game.Alice, SpellLines.Mana(row.ManaCost));

        (await game.CastAsync(game.Alice, card, target is null ? [] : [target])).Should()
            .BeTrue($"{row.Name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        await game.ResolveAsync();

        check();
        card.Zone.Should().Be(ReboundKeywordProofTests.HandCastDestination(row));
    }

    // CR 702.180a: cast from the graveyard for its harmonize cost, it does what its paragraph says and is exiled.
    private static async Task Harmonizes(CardEntity row, string cost, int seats)
    {
        using var game = PlayersGame(seats, row.Name);
        var you = game.Alice;
        var card = you.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(you, card, ZoneType.Graveyard);
        game.SetTurn(you);
        var (target, check) = Spoken(row, Lines(row.Name)[0].Text)!(game);
        FundGraveyardCast(game, you, cost);
        CastOption way;
        using (game.Game.EnterScope())
            way = CastOptions.Candidates(you, game.Context()).Single(o => ReferenceEquals(o.Card, card) && o.Alternative is not null);
        if (target is not null) game.Script(you).QueueTargets([target]);

        (await game.ActAsync(you, new PriorityAction.CastSpell(
            card, [], AlternativeCost: way.Alternative, AdditionalCosts: way.Additional))).Should().BeTrue($"{row.Name} is harmonized");
        await game.ResolveAsync();

        check();
        card.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 601.2f: with a permanent of the type, the spell is cast for that much less and does what its paragraph says.
    private static async Task CostsLessWith(CardEntity row, string type, int less, int seats)
    {
        using var game = PlayersGame(seats, row.Name);
        var you = game.Alice;
        var card = you.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(you, card, ZoneType.Hand);
        game.SetTurn(you);
        game.Place(you, type == "Vehicle" ? "Smuggler's Copter" : "Prodigal Sorcerer");
        var (target, check) = Spoken(row, Lines(row.Name)[^1].Text)!(game);
        var mana = SpellLines.Mana(row.ManaCost);
        var generic = int.Parse(new string([.. mana.TakeWhile(char.IsDigit)]), System.Globalization.CultureInfo.InvariantCulture);
        game.AddMana(you, (generic > less ? $"{generic - less}" : "") + mana.TrimStart("0123456789".ToCharArray()));

        (await game.CastAsync(you, card, target!)).Should().BeTrue($"{row.Name} is cast");
        you.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();

        check();
    }

    // CR 702.51a: a creature of one of the cost's colours is tapped for that pip and mana pays the rest. The spell then
    // does what its paragraph says.
    private static async Task Convokes(CardEntity row, int seats)
    {
        using var game = PlayersGame(seats, row.Name);
        var (you, foe) = (game.Alice, game.Players[^1]);
        var card = you.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(you, card, ZoneType.Hand);
        var countedReturn = ConvokeProofTests.CountedGraveyardReturn(row);
        var mana = SpellLines.Mana(row.ManaCost?.Replace("{X}", "", StringComparison.Ordinal));
        var (pip, helper) = mana.Contains('W') ? ('W', "Soul Warden") : mana.Contains('B') ? ('B', "Walking Corpse")
            : mana.Contains('R') ? ('R', "Goblin Piker") : ('G', "Grizzly Bears");
        var creature = (Permanent)game.Place(you, helper);

        var removal = new TargetedRemovalSpellFamily().Read(row, Lines(row.Name)[^1].Text);
        var said = Spoken(row, Lines(row.Name)[^1].Text);
        object? target;
        Action? check = null;
        if (said is not null)
        {
            game.SetTurn(you);
            (target, check) = said(game);
        }
        else if (removal is not null)
        {
            game.SetTurn(foe, StepStateType.DeclareBlockers);
            var attacker = (Permanent)game.Place(foe, "Grizzly Bears");
            using (game.Game.EnterScope()) LiveAttack.Declare(foe, you, attacker);
            target = attacker;
        }
        else
        {
            game.SetTurn(you);
            target = game.Place(you, countedReturn ? "Memnite" : "Hill Giant", ZoneType.Graveyard);
        }

        game.AddMana(you, mana.Remove(mana.IndexOf(pip), 1));
        if (countedReturn)
        {
            game.AddMana(you, "{C}");
            game.Script(you).QueueX(1);
        }
        game.Script(you).QueueTargets(target is null ? [] : [target]);
        (await game.ActAsync(you, new PriorityAction.CastSpell(
            card, [], AdditionalCosts: [new ConvokeAdditionalCost(card, [creature])]))).Should().BeTrue($"{row.Name} is cast");
        creature.IsTapped.Should().BeTrue("it convoked");
        you.ManaPool.IsEmpty.Should().BeTrue("mana paid the rest");
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard);
        if (check is not null) { check(); return; }
        var moved = (Card)target!;
        if (removal is null) moved.Zone.Should().Be(countedReturn ? ZoneType.Battlefield : ZoneType.Hand);
        else moved.Zone.Should().Be(TargetedRemovalSpellFamily.PartitionOf(removal) == TargetedRemovalSpellFamily.Exiles
            ? ZoneType.Exile : ZoneType.Graveyard);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }
}
