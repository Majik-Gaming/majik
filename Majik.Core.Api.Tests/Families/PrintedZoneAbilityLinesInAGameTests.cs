using Majik.Core.Api.Tests.WholeCards;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Records = Majik.Core.Api.Tests.DeckValidation.DeckValidation;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5068 — the activated abilities a card prints with an effect of its own for
/// its owner's hand or graveyard (<see cref="PrintedZoneAbilities"/>): channel,
/// bloodrush, renew, forecast (CR 702.57), "Discard this card: …", "Exile this
/// card from your graveyard: …" and "…: Return this card from your graveyard …".
/// <para>The reader below takes a printed line on its own, not through the
/// engine's reading: what each part of the cost needs, what each "activate
/// only" clause needs and what the effect must do. Every card all of whose
/// lines are covered (this family's, a combat keyword, "enters tapped") is played in a real game: not offered one mana short, outside its
/// timing or with its condition unmet; then activated for exactly its printed
/// cost, and the effect is what is printed.</para>
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("zone-ability")]
public sealed class PrintedZoneAbilityLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new PrintedZoneAbilityLinesInAGameTests().EveryPrintedZoneAbility_WorksForItsPrintedCost_AndDoesWhatItSays(name));

    /// <summary>Cards the reader takes whose game does not hold yet, sorted by
    /// name, each value starting with its open item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    /// <summary>The reader of these lines (<c>Majik.Core.CardText</c>).</summary>
    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("zone-ability");

    /// <summary>Lines beside the family's own that a test of the card proves
    /// (<see cref="LinesBesidePrintedZoneAbilitiesInAGameTests"/>).</summary>
    private static readonly IReadOnlySet<(string Card, int Line)> ProvedBeside =
        new HashSet<(string, int)> { ("Spirit en-Dal", 1) };

    private static readonly Regex Reminder = new(@"\s*\([^()]*\)", RegexOptions.CultureInvariant);

    /// <summary>One printed line of a card the proof plays.</summary>
    public sealed record Line(string Card, int Number, string Text, Reading Ability);

    /// <summary>Graveyard abilities on an Aura can use the same game since the card starts in the graveyard (CR 113.6b).</summary>
    public static bool Selects(CardEntity row) => row.Faces.Count == 0
        && (!row.TypeLine.Contains("Aura", StringComparison.Ordinal)
            || PrintedLines.Of(row).Any(line => GeneratedGraveyardReturn(row, line)));

    internal static bool GeneratedGraveyardReturn(CardEntity row, PrintedLine line) =>
        GeneratedCardInventory.Contains(row.Name) && Family.Read(row, line) is { } reading
        && Family.Define(reading) is [ActivatedAbilityDef
        {
            ActivatedFrom: ZoneType.Graveyard, Effect: EffectDef.ReturnFromGraveyard { Who: Affected.GraveyardSource },
        }];

    private static bool GeneratedGraveyardExile(CardEntity row, PrintedLine line) =>
        GeneratedCardInventory.Contains(row.Name) && ZoneAbilityFamily.GraveyardExileFrame(line.RecordText) is not null;

    private static bool GeneratedHandDiscard(CardEntity row, PrintedLine line) =>
        GeneratedCardInventory.Contains(row.Name) && ZoneAbilityFamily.HandDiscardFrame(line.RecordText) is not null;

    internal static bool PlaysGraveyardReturnTapCost(CardEntity row) => PrintedLines.Of(row).Any(line =>
        GeneratedGraveyardReturn(row, line) && Reading.Of(Reminder.Replace(line.Text, "").Trim()) is { } ability
        && TapPermanentsCostFamily.Read(new Phrase(ability.Cost), resolving: false) is not null);

    /// <summary>A line of a card is played when every line of the card is covered: this family's, a combat keyword, "enters
    /// tapped", or one a test of the card proves.</summary>
    public static bool Plays(CardEntity row, PrintedLine line)
    {
        if (GeneratedGraveyardReturn(row, line) || GeneratedGraveyardExile(row, line) || GeneratedHandDiscard(row, line)
            || ChannelSearch(row, line)) return true;
        var combat = FamilyRegistry.LineFamily("combat-keyword");
        var tapped = FamilyRegistry.LineFamily("enters-tapped");
        foreach (var other in PrintedLines.Of(row).Where(l => l.Number > 0))
        {
            if (Family.Reads(row, other.RecordText) || combat.Reads(row, other.RecordText) || tapped.Reads(row, other.RecordText)
                || ProvedBeside.Contains((row.Name, other.Number))
                || FixedCreatureTokenSpellInAGameTests.Selects(row)
                    && FamilyRegistry.LineFamily("fixed-creature-token-spell").Reads(row, other.RecordText)
                || (DividedSpellStepsInAGameTests.ReadsDivision(other.Text) || LookAssignmentsObserver.Reads(other.Text))
                    && OrderedStepsSpellInAGameTests.Family.Reads(row, other.RecordText)) continue;
            return false;
        }
        return true;
    }

    private static bool ChannelSearch(CardEntity row, PrintedLine line) =>
        line.Text.StartsWith("Channel — ", StringComparison.Ordinal)
        && line.Text.Contains(". That player may search their library", StringComparison.Ordinal)
        && Family.Read(row, line) is { } reading
        && Family.Define(reading) is [ActivatedAbilityDef { Effect: EffectDef.ThenForTargetController }];

    private static readonly Lazy<IReadOnlyList<Line>> Found = new(() => Family.All()
        .Where(l => !l.Text.Contains(". That player may search their library", StringComparison.Ordinal))
        .Select(l =>
        {
            var bare = Reminder.Replace(l.Text, "").Trim();
            return new Line(l.Card, l.Line, bare, Reading.Of(bare)!);
        })
        .ToList());

    /// <summary>Every card the proof plays.</summary>
    public static IReadOnlyList<string> PlayedCards => Family.PlayedCards();

    /// <summary>The lines this proof claims, as a done record cites them.</summary>
    public static IEnumerable<((string Card, int Line), string Citation)> Claims() => Family.Claims();

    public static TheoryData<string> Cards() => Family.Cards();

    [Fact]
    public void EveryCostPartTheReaderTakes_HasAGameThatPaysIt()
    {
        ZoneAbilityFamily.CostParts.Where(p => Reading.Part(p) is null).Should().BeEmpty("the proof arranges every part of a cost the reader takes");
    }

    [Fact]
    public void TheListsAreSorted_AndTheProofPlaysCards()
    {
        NotYet.Keys.Should().BeInAscendingOrder(StringComparer.Ordinal);
        NotYet.Values.Should().OnlyContain(v => Regex.IsMatch(v, @"^#\d+ "), "each entry starts with its open item");
        NotYet.Keys.Except(Found.Value.Select(l => l.Card)).Should().BeEmpty("an entry names a card the proof would play");
        Claims().Select(c => c.Citation).Should().OnlyContain(c => !c.Contains(','), "a citation has no comma: the record separates proofs with one");
        PlayedCards.Should().HaveCountGreaterThan(40);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryPrintedZoneAbility_WorksForItsPrintedCost_AndDoesWhatItSays(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        foreach (var line in Found.Value.Where(l => l.Card == name))
            await Play(row, line.Ability, $"{name}: {line.Text}");
        if (PrintedLines.Of(row).Any(line => ChannelSearch(row, line)))
            await GeneratedDefinitions.ZonePermissionsAndSearchesInAGameTests.PlayChannelSearch(name, seats: 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheGraveyardExileGameRejectsAnAbsentDrawOrTheWrongDrawer(bool removeDraw)
    {
        const string name = "Cobbled Lancer";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(row).Single(line => GeneratedGraveyardExile(row, line));
        await PlayLineAtSeats(row, line, 2);
        using var altered = DefinitionBuild.Altering(definition =>
        {
            if (definition.Name != name) return definition;
            var face = Assert.Single(definition.Faces);
            EffectDef change = removeDraw
                ? new EffectDef.Draw(new QuantityDef.Fixed(0))
                : new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Opponents), new QuantityDef.Fixed(1));
            var abilities = Seq.Of(face.Abilities.Select(ability =>
                ability is ActivatedAbilityDef { ActivatedFrom: ZoneType.Graveyard } activation
                    ? activation with { Effect = change, SourceParagraph = new FaceParagraph(line.Number, line.Text) }
                    : ability).ToArray());
            return new CardDefinition(name, definition.Layout, Seq.Of(new FaceDef(face.Printed, abilities, face.Spell)),
                definition.DefinitionKey);
        });
        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => PlayLineAtSeats(row, line, 2));
    }

    internal static async Task PlayLineAtSeats(CardEntity row, PrintedLine line, int seats)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        if (ChannelSearch(row, line))
        {
            await GeneratedDefinitions.ZonePermissionsAndSearchesInAGameTests.PlayChannelSearch(row.Name, seats);
            return;
        }
        var bare = LineText.Bare(line.Text);
        var reading = Reading.Of(bare) ?? throw new InvalidOperationException($"No zone ability game for {row.Name}: {bare}");
        await Play(row, reading, $"{row.Name}: {bare}");
    }

    private static async Task Play(CardEntity row, Reading reading, string because)
    {
        // Each "activate only" clause, unmet in a game that has everything else.
        foreach (var clause in reading.Riders.Where(c => c != "once each turn"))
        {
            var (unready, held, _) = await Table(row, reading, unmet: clause);
            using var disposedUnready = unready;
            Offered(unready, held).Should().BeFalse($"activate only {clause}: {because}");
        }
        // One mana short.
        if (reading.Pool().Count > 0)
        {
            var (poor, held, _) = await Table(row, reading, manaShort: true);
            using var disposedPoor = poor;
            Offered(poor, held).Should().BeFalse($"one mana short: {because}");
        }

        // CR 508.1 — with no creature attacking, "target attacking creature"
        // has no target.
        if (reading.Effect.StartsWith("Target attacking creature", StringComparison.Ordinal))
        {
            var (idle, held, _) = await Table(row, reading);
            using var disposedIdle = idle;
            LiveAttack.End(idle.Game.Alice);
            Offered(idle, held).Should().BeFalse($"nothing attacks: {because}");
        }
        // CR 702.57b — only the owner's upkeep.
        if (reading.Forecast)
        {
            var (theirs, held, _) = await Table(row, reading);
            using var disposedTheirs = theirs;
            theirs.Game.SetTurn(theirs.Game.Bob, StepStateType.Upkeep);
            Offered(theirs, held).Should().BeFalse($"an opponent's upkeep: {because}");
        }

        var (table, subject, outcome) = await Table(row, reading);
        using var disposed = table;
        var revealed = table.Game.Record<CardRevealedEvent>();
        var (game, alice, bob) = (table.Game, table.Game.Alice, table.Game.Bob);
        Offered(table, subject).Should().BeTrue($"with its cost and conditions: {because}");
        var ability = table.Ability(subject);
        ability.IsSorcerySpeed.Should().Be(reading.Riders.Contains("as a sorcery"), because);

        var life = alice.LifeTotal;
        if (reading.HasX) game.Script(alice).QueueX(Reading.X);
        (await game.ActivateAsync(alice, ability, outcome.Targets)).Should().BeTrue(because);

        // CR 602.2b — the costs are paid on activation.
        alice.ManaPool.Total.Should().Be(0, $"the printed cost is all of the pool: {because}");
        alice.LifeTotal.Should().Be(life - reading.Life, because);
        subject.Zone.Should().Be(reading.PaysWithItself, because);
        // One more than the cost asks was there: exactly the printed number is paid.
        foreach (var (cards, zone, count) in table.CostCards)
        {
            cards.Should().HaveCount(count + 1, because);
            var paid = zone == ZoneType.Battlefield
                ? cards.Count(c => ((Permanent)c).IsTapped)
                : cards.Count(c => c is Permanent { IsToken: true } ? c.Zone != ZoneType.Battlefield : c.Zone == zone);
            paid.Should().Be(count, $"paid for the cost: {because}");
        }
        game.Services.Stack.Count.Should().Be(1, because);
        if (reading.Forecast)
            revealed.Should().ContainSingle(because).Which.Card.Should().BeSameAs(subject);

        var handBefore = alice.Zones.Hand.GetCards().ToList();
        var returnsSource = reading.Zone == ZoneType.Graveyard && reading.PaysWithItself == ZoneType.Graveyard
            && reading.Effect.StartsWith("Return this card from your graveyard", StringComparison.Ordinal);
        if (returnsSource)
        {
            // CR 603.3: when the card enters, its other abilities wait until the return has resolved.
            using var scope = game.Game.EnterScope();
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(alice));
        }
        else await game.ResolveAsync();
        game.Services.Stack.Count.Should().Be(0, because);
        // CR 602.5b — once each turn, whatever mana is there; again next turn.
        if (reading.Riders.Contains("once each turn"))
        {
            foreach (var symbol in reading.Pool()) game.AddMana(alice, symbol);
            Offered(table, subject).Should().BeFalse($"once each turn: {because}");
            game.SetTurn(alice, StepStateType.Upkeep, turn: 3);
            Offered(table, subject).Should().BeTrue($"the next turn: {because}");
        }
        await outcome.Check(handBefore, because);
        bob.LifeTotal.Should().Be(table.BobLife, because);
        if (returnsSource && TapPermanentsCostFamily.Read(new Phrase(reading.Cost), resolving: false) is not null)
            await TwoPaidReturnsCannotReturnALaterObject(row, reading, because);
    }

    // CR 602.2b, 400.7: each activation pays with a fresh group. Neither activation can move the later graveyard object.
    private static async Task TwoPaidReturnsCannotReturnALaterObject(CardEntity row, Reading reading, string because)
    {
        var (table, source, _) = await Table(row, reading);
        using var disposed = table;
        var game = table.Game;
        var owner = game.Alice;
        var ability = table.Ability(source);
        var cost = Assert.Single(reading.CostParts);
        Assert.True(await game.ActivateAsync(owner, ability), because);
        Assert.False(Offered(table, source), because);
        cost.Arrange(table);
        Assert.True(await game.ActivateAsync(owner, ability), because);
        Assert.Equal(2, game.Services.Stack.Count);
        var paid = table.CostCards.Sum(group => group.Count);
        Assert.Equal(paid, table.CostCards.SelectMany(group => group.Cards).OfType<Permanent>().Count(card => card.IsTapped));

        await ScenarioKit.Cast(game, game.Bob, "Cling to Dust", "B", source);
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(owner));
        Assert.Equal(ZoneType.Exile, source.Zone);
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(paid, table.CostCards.SelectMany(group => group.Cards).OfType<Permanent>().Count(card => card.IsTapped));
    }

    private static bool Offered(Board board, Card card) =>
        PriorityLegalActions.Build(board.Game.Context(board.Game.Alice)).ActivatableAbilities
            .Any(a => a.PermanentInstanceId == card.InstanceId);

    /// <summary>A game set up for one activation.</summary>
    internal sealed class Board : IDisposable
    {
        public required TestGame Game { get; init; }

        /// <summary>For each part of the cost, the cards it can take (one more
        /// than it asks), where a paid one must be afterwards (the battlefield
        /// for what it taps) and how many it takes.</summary>
        public List<(IReadOnlyList<ICard> Cards, ZoneType Zone, int Count)> CostCards { get; } = [];

        public int BobLife { get; set; } = 20;

        public ActivatedAbility Ability(Card card) =>
            card.Abilities.OfType<ActivatedAbility>().Single(a => a.KeywordName is null && ActivationZone.IsOffBattlefield(a));

        public void Dispose() => Game.Dispose();
    }

    private static async Task<(Board Board, Card Card, Outcome Outcome)> Table(CardEntity row, Reading reading, string? unmet = null, bool manaShort = false)
    {
        string[] library = ["Grizzly Bears", "Wastes", "Swamp", "Wastes", "Wastes", "Wastes"];
        var game = new TestGame(alice: new(Deck: library), bob: new(Deck: ["Wastes", "Wastes", "Wastes", "Wastes"]));
        NodePilot.Table.Count();
        var board = new Board { Game = game };
        var (alice, bob) = (game.Alice, game.Bob);
        var card = game.Place(alice, row.Name, reading.Zone);
        foreach (var part in reading.CostParts) part.Arrange(board);
        game.SetTurn(alice);

        var outcome = Outcome.Of(reading.Effect, row, board, card)
            ?? throw new InvalidOperationException($"no check for the effect: {row.Name}");
        foreach (var clause in reading.Riders) await Meet(board, clause, met: clause != unmet);

        var pool = reading.Pool();
        foreach (var symbol in manaShort ? pool.Skip(1) : pool) game.AddMana(alice, symbol);
        return (board, card, outcome);
    }

    private static async Task Meet(Board board, string clause, bool met)
    {
        var game = board.Game;
        var (alice, bob) = (game.Alice, game.Bob);
        void Put(string name, int count, ZoneType zone = ZoneType.Battlefield)
        {
            for (var i = 0; i < count; i++) game.Place(alice, name, zone);
        }

        switch (clause)
        {
            case "as a sorcery":
                if (!met) game.SetTurn(alice, StepStateType.Upkeep);
                break;
            case "during your turn":
                if (!met) game.SetTurn(bob);
                break;
            case "during your upkeep":
                if (met) game.SetTurn(alice, StepStateType.Upkeep);
                break;
            case "once each turn":
                break;
            case "if an opponent lost life this turn":
            case "if an opponent was dealt damage this turn":
                if (!met) break;
                var shock = game.Place(alice, "Shock", ZoneType.Hand);
                game.AddMana(alice, "R");
                (await game.CastAsync(alice, shock, bob)).Should().BeTrue();
                await game.ResolveAsync();
                board.BobLife = bob.LifeTotal;
                break;
            case "if an opponent has three or more poison counters":
                bob.AddPoisonCounters(met ? 3 : 2);
                break;
            case "if you have one or fewer cards in hand":
                if (!met) Put("Wastes", 2, ZoneType.Hand);
                break;
            case "if you control an enchantment":
                // One that leaves the made creatures as printed.
                if (met) Put("Phyrexian Arena", 1);
                break;
            case "if you control a legendary creature":
                Put(met ? "Isamaru, Hound of Konda" : "Grizzly Bears", 1);
                break;
            case "if you control three or more artifacts":
                Put("Ornithopter", met ? 3 : 2);
                break;
            case "if you control a Vivien planeswalker":
                Put(met ? "Vivien Reid" : "Jace Beleren", 1);
                break;
            case "if there are four or more card types among cards in your graveyard":
                // The card itself is a creature card.
                Put("Wastes", 1, ZoneType.Graveyard);
                Put("Lightning Bolt", 1, ZoneType.Graveyard);
                if (met) Put("Glorious Anthem", 1, ZoneType.Graveyard);
                break;
            case "if there are eight or more permanent cards in your graveyard":
                Put("Wastes", met ? 7 : 6, ZoneType.Graveyard);
                break;
            default:
                throw new InvalidOperationException($"a clause the proof does not set up: {clause}");
        }
    }

    // ── reading a printed line ──────────────────────────────────────────────

    /// <summary>One part of a printed cost other than mana and the card
    /// itself: what the game needs so it can be paid.</summary>
    internal sealed record CostPart(Action<Board> Arrange);

    /// <summary>A printed line of the family.</summary>
    public sealed record Reading(ZoneType Zone, string Cost, string Effect, IReadOnlyList<string> Riders)
    {
        internal const int X = 2;

        public bool HasX => Cost.Contains("{X}", StringComparison.Ordinal);

        /// <summary>CR 702.57 — the one family line that reveals the card.</summary>
        public bool Forecast => Cost.Split(", ").Any(IsReveal);

        private static bool IsReveal(string part) => ZoneAbilityFamily.IsReveal(part);

        public int Life => Regex.Match(Cost, @"Pay (\d+) life") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;

        /// <summary>Where the card is once the cost is paid.</summary>
        public ZoneType PaysWithItself =>
            Cost.Contains("Discard this card", StringComparison.Ordinal) ? ZoneType.Graveyard
            : Cost.Contains("Exile this card from your graveyard", StringComparison.Ordinal) ? ZoneType.Exile
            : Forecast ? ZoneType.Hand
            : ZoneType.Graveyard;

        internal IReadOnlyList<CostPart> CostParts => Cost.Split(", ").Select(Part).OfType<CostPart>().ToList();

        /// <summary>The mana that pays the cost exactly, one entry per mana; a
        /// coloured one first.</summary>
        public IReadOnlyList<string> Pool()
        {
            var pool = new List<string>();
            foreach (var part in Cost.Split(", ").Where(ZoneAbilityFamily.IsMana))
            {
                foreach (Match symbol in Regex.Matches(part, @"\{([^}]+)\}"))
                {
                    var s = symbol.Groups[1].Value;
                    if (s == "X") pool.AddRange(Enumerable.Repeat("1", X));
                    else if (int.TryParse(s, out var generic)) pool.AddRange(Enumerable.Repeat("1", generic));
                    // A hybrid symbol is paid with its first colour (CR 107.4e).
                    else pool.Add(s.Split('/')[0]);
                }
            }
            pool.Reverse();
            return pool;
        }

        /// <summary>The line's reading, or null when a part of it is one the
        /// proof does not play.</summary>
        public static Reading? Of(string bare) =>
            ZoneAbilityFamily.ReadAbility(bare) is { } a ? new Reading(a.Zone, a.Cost, a.Effect, a.Riders) : null;

        internal static CostPart? Part(string part)
        {
            static CostPart Of(Action<Board> arrange) => new(arrange);
            static CostPart Holds(string name, int count, ZoneType from, ZoneType to) => Of(board =>
            {
                var cards = new List<ICard>();
                for (var i = 0; i <= count; i++) cards.Add(board.Game.Place(board.Game.Alice, name, from));
                board.CostCards.Add((cards, to, count));
            });
            static CostPart Tokens(PredefinedToken token, int count) => Of(board =>
            {
                using var scope = board.Game.Game.EnterScope();
                var made = TokenFactory.CreatePredefined(token, board.Game.Alice, count + 1, zones: board.Game.Services.Zones);
                board.CostCards.Add((made.Cast<ICard>().ToList(), ZoneType.Graveyard, count));
            });

            var battlefield = ZoneType.Battlefield;
            var graveyard = ZoneType.Graveyard;
            var handZone = ZoneType.Hand;
            if (TapPermanentsCostFamily.Read(new Phrase(part), resolving: false) is { } tap)
                return Holds("Woodland Changeling", tap.Count, battlefield, battlefield);
            return part switch
            {
                "Pay 3 life" => Of(static _ => { }),
                "Discard a card" => Holds("Wastes", 1, handZone, graveyard),
                "Discard two cards" => Holds("Wastes", 2, handZone, graveyard),
                "Discard three cards" => Holds("Wastes", 3, handZone, graveyard),
                "Discard a creature card" => Holds("Grizzly Bears", 1, handZone, graveyard),
                "Sacrifice a creature" => Holds("Grizzly Bears", 1, battlefield, graveyard),
                "Sacrifice a Food" => Tokens(PredefinedToken.Food, 1),
                "Sacrifice three Foods" => Tokens(PredefinedToken.Food, 3),
                "Sacrifice two Treasures" => Tokens(PredefinedToken.Treasure, 2),
                "Sacrifice two Blood tokens" => Tokens(PredefinedToken.Blood, 2),
                "Sacrifice two artifacts" => Holds("Ornithopter", 2, battlefield, graveyard),
                "Sacrifice two enchantments" => Holds("Glorious Anthem", 2, battlefield, graveyard),
                "Exile seven other cards from your graveyard" => Holds("Wastes", 7, graveyard, ZoneType.Exile),
                "Exile two other creature cards from your graveyard" => Holds("Grizzly Bears", 2, graveyard, ZoneType.Exile),
                "Exile three artifact cards from your graveyard" => Holds("Ornithopter", 3, graveyard, ZoneType.Exile),
                "Exile an instant or sorcery card from your graveyard" => Holds("Lightning Bolt", 1, graveyard, ZoneType.Exile),
                _ => null,
            };
        }
    }

    // ── what an effect must do ──────────────────────────────────────────────

    private sealed record Outcome(object[] Targets, Func<IReadOnlyList<ICard>, string, Task> Check)
    {
        private const string Returns = ZoneAbilityEffects.Returns;
        private const string Library = ZoneAbilityEffects.Library;
        private const string TokenShape = ZoneAbilityEffects.TokenShape;
        private const string Treasure = ZoneAbilityEffects.Treasure;
        private const string Draw = ZoneAbilityEffects.Draw;
        private const string DrawDiscard = ZoneAbilityEffects.DrawDiscard;
        private const string KeepOneOfTwo = ZoneAbilityEffects.KeepOneOfTwo;
        private const string Gain = ZoneAbilityEffects.Gain;
        private const string GainSurveil = ZoneAbilityEffects.GainSurveil;
        private const string Scry = ZoneAbilityEffects.Scry;
        private const string CountersOnTarget = ZoneAbilityEffects.CountersOnTarget;
        private const string CountersOnEach = ZoneAbilityEffects.CountersOnEach;
        private const string Pump = ZoneAbilityEffects.Pump;
        private const string CounterItem = ZoneAbilityEffects.CounterItem;
        private const string KeywordCounters = ZoneAbilityEffects.KeywordCounters;
        private const string BecomesType = ZoneAbilityEffects.BecomesType;
        private const string DestroyFlyer = ZoneAbilityEffects.DestroyFlyer;
        private const string BasicLand = ZoneAbilityEffects.BasicLand;

        private static Outcome Sync(object[] targets, Action<IReadOnlyList<ICard>, string> check) =>
            new(targets, (hand, because) =>
            {
                check(hand, because);
                return Task.CompletedTask;
            });

        public static Outcome? Of(string effect, CardEntity row, Board board, Card card)
        {
            var game = board.Game;
            var (alice, bob) = (game.Alice, game.Bob);
            Match m;
            bool Is(string shape) => (m = Regex.Match(effect, shape)).Success;
            List<ICard> Hand() => alice.Zones.Hand.GetCards().ToList();
            List<Permanent> NewTokens(HashSet<ICard> before) =>
                alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken && !before.Contains(p)).ToList();

            if (Is(Returns))
            {
                var back = m;
                var life = alice.LifeTotal - (back.Groups["lose"].Success ? 1 : 0);
                return new Outcome([], async (before, because) =>
                {
                    if (back.Groups["hand"].Success)
                    {
                        card.Zone.Should().Be(ZoneType.Hand, because);
                        return;
                    }
                    card.Zone.Should().Be(ZoneType.Battlefield, because);
                    var permanent = (Permanent)card;
                    var tapped = back.Groups["tapped"].Success
                        || PrintedLines.Of(row).Any(l => FamilyRegistry.LineFamily("enters-tapped").Reads(row, l.RecordText));
                    permanent.IsTapped.Should().Be(tapped, because);
                    var finality = back.Groups["kind"].Value == "finality" ? 1 : 0;
                    permanent.Counters.Count(CounterType.Finality).Should().Be(finality, because);
                    permanent.Counters.Count(CounterType.PlusOnePlusOne)
                        .Should().Be(back.Groups["kind"].Value == "+1/+1" ? (back.Groups["n"].Value == "two" ? 2 : 1) : 0, because);
                    alice.LifeTotal.Should().Be(life, because);
                    if (finality == 0) return;
                    // CR 122.1h — with a finality counter it is exiled instead of dying.
                    var murder = game.Place(alice, "Murder", ZoneType.Hand);
                    game.AddMana(alice, "1BB");
                    (await game.CastAsync(alice, murder, card)).Should().BeTrue(because);
                    await game.ResolveAsync();
                    card.Zone.Should().Be(ZoneType.Exile, because);
                });
            }
            if (Is(Library))
            {
                var index = m.Groups["top"].Success ? 0 : m.Groups["nth"].Value == "second" ? 1 : 2;
                return Sync([], (_, because) => alice.Zones.Library.GetCards().ElementAt(index).Should().BeSameAs(card, because));
            }
            if (Is(TokenShape) || Is(Treasure))
            {
                var shape = Regex.Match(effect, TokenShape);
                var before = alice.Zones.Battlefield.GetCards().ToHashSet();
                return Sync([], (_, because) =>
                {
                    var made = NewTokens(before);
                    if (!shape.Success)
                    {
                        made.Should().ContainSingle(because).Which.Name.Should().Be("Treasure Token");
                        return;
                    }
                    made.Should().HaveCount(shape.Groups["n"].Value == "two" ? 2 : 1, because);
                    var colors = shape.Groups["colors"].Value.Split(" and ").Where(c => c != "colorless")
                        .Select(c => Enum.Parse<ManaColor>(c, ignoreCase: true)).ToList();
                    foreach (var token in made)
                    {
                        (token.GetEffectivePower(), token.GetEffectiveToughness())
                            .Should().Be((int.Parse(shape.Groups["p"].Value), int.Parse(shape.Groups["t"].Value)), because);
                        CardColors.GetColors(token).Should().BeEquivalentTo(colors, because);
                        foreach (var type in shape.Groups["types"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                            CurrentCharacteristics.HasSubtype(token, Enum.Parse<CardSubtype>(type)).Should().BeTrue(because);
                        CurrentCharacteristics.HasType(token, CardType.Artifact).Should().Be(shape.Groups["artifact"].Success, because);
                        CombatAbilities.HasFlying(token).Should().Be(shape.Groups["flying"].Success, because);
                    }
                });
            }
            if (Is(Draw))
                return Sync([], (before, because) => Hand().Should().HaveCount(before.Count + 1, because));
            if (Is(DrawDiscard))
            {
                var buried = alice.Zones.Graveyard.GetCards().Count();
                return Sync([], (before, because) =>
                {
                    Hand().Should().HaveCount(before.Count + 1, because);
                    // The card itself went to exile to pay; the discard is the one new card there.
                    alice.Zones.Graveyard.GetCards().Should().HaveCount(buried, because);
                    alice.Zones.Library.GetCards().Should().HaveCount(4, because);
                });
            }
            if (Is(KeepOneOfTwo))
            {
                var top = alice.Zones.Library.GetCards().Take(2).ToList();
                game.Script(alice).QueueLibraryPick(offered => offered.Last());
                return Sync([], (_, because) =>
                {
                    top[1].Zone.Should().Be(ZoneType.Hand, because);
                    top[0].Zone.Should().Be(ZoneType.Graveyard, because);
                });
            }
            if (Is(Gain))
            {
                var life = alice.LifeTotal + int.Parse(m.Groups["n"].Value);
                return Sync([], (_, because) => alice.LifeTotal.Should().Be(life, because));
            }
            if (Is(GainSurveil))
            {
                var life = alice.LifeTotal + 2;
                var top = alice.Zones.Library.GetCards().First();
                game.Script(alice).QueueSurveilDecision(new SurveilAction.SurveilDecision([top], []));
                return Sync([], (_, because) =>
                {
                    alice.LifeTotal.Should().Be(life, because);
                    top.Zone.Should().Be(ZoneType.Graveyard, because);
                });
            }
            if (Is(Scry))
            {
                var seen = alice.Zones.Library.GetCards().Take(2).ToList();
                game.Script(alice).QueueScryDecision(new ScryAction.ScryDecision(seen, []));
                return Sync([], (_, because) =>
                    alice.Zones.Library.GetCards().TakeLast(2).Should().BeEquivalentTo(seen, because));
            }
            if (Is(CountersOnTarget))
            {
                var bears = (Creature)game.Place(alice, "Grizzly Bears");
                var count = m.Groups["n"].Value == "two" ? 2 : 1;
                var keyword = m.Groups["kw"];
                return new Outcome([bears], async (_, because) =>
                {
                    bears.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(count, because);
                    if (!keyword.Success) return;
                    CombatAbilities.HasKeyword(bears, keyword.Value).Should().BeTrue(because);
                    await game.RunTurnAsync(bob);
                    CombatAbilities.HasKeyword(bears, keyword.Value).Should().BeFalse($"until end of turn: {because}");
                });
            }
            if (Is(CountersOnEach))
            {
                var mine = (Creature)game.Place(alice, "Grizzly Bears");
                var theirs = (Creature)game.Place(bob, "Grizzly Bears");
                return Sync([], (before, because) =>
                {
                    mine.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1, because);
                    theirs.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0, because);
                    Hand().Should().HaveCount(before.Count + 1, because);
                });
            }
            if (Is(KeywordCounters))
            {
                var bears = (Creature)game.Place(alice, "Grizzly Bears");
                var other = (Creature)game.Place(alice, "Grizzly Bears");
                var items = Regex.Matches(m.Groups["list"].Value, @"(a|two) (\+1/\+1|[a-z]+) counters?")
                    .Select(i => (Count: i.Groups[1].Value == "two" ? 2 : 1, Kind: i.Groups[2].Value)).ToList();
                return new Outcome([bears], async (_, because) =>
                {
                    var plus = items.Where(i => i.Kind == "+1/+1").Sum(i => i.Count);
                    foreach (var turnPassed in new[] { false, true })
                    {
                        // Counters stay (CR 122.1), with the keywords they give (CR 122.1b).
                        if (turnPassed) await game.RunTurnAsync(bob);
                        (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((2 + plus, 2 + plus), because);
                        foreach (var (count, kind) in items.Where(i => i.Kind != "+1/+1"))
                        {
                            bears.Counters.All.Single(c => string.Equals(c.Key.Name, kind, StringComparison.OrdinalIgnoreCase))
                                .Value.Should().Be(count, because);
                            CombatAbilities.HasKeyword(bears, kind).Should().BeTrue(because);
                            CombatAbilities.HasKeyword(other, kind).Should().BeFalse(because);
                        }
                    }
                });
            }
            if (Is(BecomesType))
            {
                var bears = (Creature)game.Place(alice, "Grizzly Bears");
                var type = Enum.Parse<CardSubtype>(m.Groups["type"].Value);
                var (power, toughness) = (int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value));
                return new Outcome([bears], async (_, because) =>
                {
                    (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((2 + power, 2 + toughness), because);
                    CurrentCharacteristics.HasSubtype(bears, type).Should().BeTrue(because);
                    CurrentCharacteristics.HasSubtype(bears, CardSubtype.Bear).Should().BeTrue($"in addition to its other types: {because}");
                    await game.RunTurnAsync(bob);
                    (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((2, 2), $"until end of turn: {because}");
                    CurrentCharacteristics.HasSubtype(bears, type).Should().BeFalse($"until end of turn: {because}");
                });
            }
            if (Is(Pump))
            {
                var bears = (Creature)game.Place(alice, "Grizzly Bears");
                Creature? bystander = null;
                if (m.Groups["attacking"].Success)
                {
                    bystander = (Creature)game.Place(alice, "Grizzly Bears");
                    game.SetTurn(alice, StepStateType.DeclareAttackers);
                    LiveAttack.Declare(alice, bob, bears);
                }
                var power = m.Groups["p"].Success ? int.Parse(m.Groups["p"].Value) : 0;
                var toughness = m.Groups["t"].Success ? int.Parse(m.Groups["t"].Value) : 0;
                var keyword = m.Groups["kw"];
                return new Outcome([bears], async (_, because) =>
                {
                    (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((2 + power, 2 + toughness), because);
                    if (keyword.Success) CombatAbilities.HasKeyword(bears, keyword.Value).Should().BeTrue(because);
                    if (bystander is not null)
                    {
                        (bystander.GetEffectivePower(), bystander.GetEffectiveToughness()).Should().Be((2, 2), because);
                        LiveAttack.End(alice);
                    }
                    await game.RunTurnAsync(bob);
                    (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((2, 2), $"until end of turn: {because}");
                    if (keyword.Success) CombatAbilities.HasKeyword(bears, keyword.Value).Should().BeFalse($"until end of turn: {because}");
                });
            }
            if (Is(DestroyFlyer))
            {
                var crow = (Creature)game.Place(bob, "Storm Crow");
                var bears = (Creature)game.Place(bob, "Grizzly Bears");
                return Sync([crow], (_, because) =>
                {
                    crow.Zone.Should().Be(ZoneType.Graveyard, because);
                    bears.Zone.Should().Be(ZoneType.Battlefield, because);
                });
            }
            if (Is(BasicLand))
            {
                var swamp = alice.Zones.Library.GetCards().First(c => c.Name == "Swamp");
                game.Script(alice).QueueLibraryPick(found => found.First(c => c.Name == "Swamp"));
                return Sync([], (_, because) =>
                {
                    swamp.Zone.Should().Be(ZoneType.Battlefield, because);
                    ((Permanent)swamp).IsTapped.Should().BeTrue(because);
                });
            }
            return null;
        }
    }
}
