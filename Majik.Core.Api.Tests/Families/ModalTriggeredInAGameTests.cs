using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("modal-triggered")]
public sealed partial class ModalTriggeredInAGameTests
{
    private const string Atsushi = "Atsushi, the Blazing Sky";
    private const string Header = "When Atsushi dies, choose one —";
    private const string ExileMode = "Exile the top two cards of your library. Until the end of your next turn, you may play those cards.";
    private const string TreasureMode = "Create three Treasure tokens.";
    private const string Paragraph = Header + "\n• " + ExileMode + "\n• " + TreasureMode;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name is Atsushi or Gargaroth or Kavu
        || FamilyCards.IsRow(card) && NamedCardFactory.DeclaredDefinitionOf(card.Name) is { Faces: [var face] }
            && face.Abilities.Any(ability => ability is TriggeredAbilityDef { Effect: EffectDef.Modal });

    public static TheoryData<string> Cards() => new ModalTriggeredLineFamily().Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [PlaysEveryMode]
    public Task EveryModeDoesWhatItsWordsDo(string card) => LineGame.Play(card, []);

    [Fact]
    public void TheOwnedParagraphReadsAndWritesTheWholeTypedTrigger()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Atsushi)!;
        var printed = Assert.Single(PrintedLines.Of(card), line => line.IsModal);
        var family = new ModalTriggeredLineFamily();
        var reading = family.Read(card, printed);
        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(printed.RecordText);
        family.Uncite(family.Cite(reading!), card).Should().Be(reading);
        Grammar.Engine.ReadLine<LineReading>(printed, card, out var grammar).Should().Be(reading);
        grammar.Targets.Should().BeEmpty();

        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading!)!.Value));
        var modal = Assert.IsType<EffectDef.Modal>(frame.Effect);
        modal.Modes.Select(mode => mode.Text).Should().Equal(ExileMode, TreasureMode);
        modal.Modes[0].Effect.Should().Be(new EffectDef.ExileTopForPlay(2) { Expiry = ExilePlayExpiry.EndOfYourNextTurn });
        modal.Modes[1].Effect.Should().BeOfType<EffectDef.CreatePredefinedTokens>();
        var written = ((IAbilitySourceWriter)family).TryWriteAbility(frame, Atsushi);
        written.Should().NotBeNull();
        written!.Value.Call.Should().Contain("new EffectDef.Modal(1, 1,")
            .And.NotContain(ExileMode).And.NotContain(TreasureMode);

        using var game = new TestGame();
        var source = game.Place(game.Alice, Atsushi);
        OracleTriggeredAbilityBinder.Bind(source, card, game.Alice).Should().ContainSingle();
        source.Abilities.OfType<TriggeredAbility>().Should().ContainSingle();

        var another = new CardEntity
        {
            Name = "Fixture Dragon", TypeLine = "Creature — Dragon", Layout = "normal",
            OracleText = Paragraph.Replace("When Atsushi dies", "When this creature dies", StringComparison.Ordinal),
        };
        var anotherReading = family.Read(another, PrintedLines.Of(another)[1]);
        Assert.NotNull(anotherReading);
        family.TryRender(anotherReading).Should().Be(PrintedLines.Of(another)[1].RecordText);
        OracleTriggeredAbilityBinder.Bind(source, another, game.Alice).Should().ContainSingle();
    }

    [Theory]
    [InlineData(Header + "\n• " + ExileMode + "\n• " + TreasureMode + "\n• Draw a card.", 3, 1)]
    [InlineData(Header + "\n• " + TreasureMode + "\n• " + ExileMode, 2, 1)]
    [InlineData(Header + "\n• " + ExileMode + "\n• Create two Treasure tokens.", 2, 1)]
    [InlineData("When Atsushi dies, choose up to one —\n• " + ExileMode + "\n• " + TreasureMode, 2, 0)]
    public void KnownInstructionsReadInEitherOrderAndAtThePrintedChoiceBounds(string oracle, int count, int min)
    {
        var card = Host(oracle);
        var line = Assert.Single(PrintedLines.Of(card), item => item.IsModal);
        var family = new ModalTriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.DefineOn(card, reading)!.Value));
        var modal = Assert.IsType<EffectDef.Modal>(frame.Effect);
        Assert.Equal((min, 1, count), (modal.Min, modal.Max, modal.Modes.Count));
        Assert.Equal(line.Parts.Skip(1).Select(part => part.Text[2..]), modal.Modes.Select(mode => mode.Text));
    }

    [Theory]
    [InlineData(Header)]
    [InlineData(Header + "\n• " + ExileMode)]
    [InlineData(Header + " • " + ExileMode + " • " + TreasureMode)]
    [InlineData(Header + "\nFlying\n• " + ExileMode + "\n• " + TreasureMode)]
    [InlineData(Header + "\n• " + ExileMode + "\n• " + TreasureMode + " Draw a card.")]
    [InlineData("When Atsushi dies, choose one or both —\n• " + ExileMode + "\n• " + TreasureMode + "\n• Draw a card.")]
    [InlineData("When Atsushi dies, if it was blocked this turn, choose one —\n• " + ExileMode + "\n• " + TreasureMode)]
    [InlineData("Station\n7+ | " + Paragraph)]
    [InlineData("Station\n7+ | Flying\n" + Paragraph)]
    [InlineData("Target creature gains “" + Paragraph + "”")]
    [InlineData(Header + "\n• “" + ExileMode + "”\n• " + TreasureMode)]
    [InlineData("Solved — " + Paragraph)]
    public void IncompleteUnsupportedAndScopedParagraphsHaveNoReadingOrFallback(string oracle)
    {
        var host = Host(oracle);
        var family = new ModalTriggeredLineFamily();
        foreach (var line in PrintedLines.Of(host))
        {
            family.Read(host, line).Should().BeNull();
            family.Read(host, line.RecordText).Should().BeNull();
            Grammar.Engine.ReadLine<LineReading>(line, host, out _)?.Family.Should().NotBe(family.Name);
        }

        using var game = new TestGame();
        var source = game.Place(game.Alice, Atsushi);
        OracleTriggeredAbilityBinder.Bind(source, host, game.Alice).Should().BeEmpty();
    }

    [Theory]
    [InlineData("“", "”", "“", "”")]
    [InlineData("\"", "\"", "“", "”")]
    [InlineData("“", "”", "\"", "\"")]
    [InlineData("\"", "\"", "\"", "\"")]
    public void AStandaloneModalTriggerSurvivesAnIdenticalNestedGrant(
        string outerOpen, string outerClose, string innerOpen, string innerClose)
    {
        var grant = $"Equipped creature has {outerOpen}{{T}}: Create a Dragon token with {innerOpen}Flying\n" +
            Paragraph + innerClose + " Activate only as a sorcery." + outerClose;
        var quotedOnly = Host(grant);
        var family = new ModalTriggeredLineFamily();
        var ordinary = Host(Paragraph);
        var ownedText = Assert.Single(PrintedLines.Of(ordinary), line => line.IsModal).RecordText;
        var reading = Assert.IsType<LineReading>(family.Read(ordinary, ownedText));
        var quoted = Assert.Single(PrintedLines.Of(quotedOnly), line => line.IsModal);

        using var game = new TestGame();
        var source = game.Place(game.Alice, Atsushi);
        family.Read(quotedOnly, quoted).Should().BeNull();
        family.Read(quotedOnly, ownedText).Should().BeNull();
        Grammar.Engine.ReadLine<LineReading>(ownedText, quotedOnly, out _).Should().BeNull();
        OracleTriggeredAbilityBinder.Bind(source, quotedOnly, game.Alice).Should().BeEmpty();

        foreach (var oracle in new[] { Paragraph + "\n" + grant, grant + "\n" + Paragraph })
        {
            var host = Host(oracle);
            var modals = PrintedLines.Of(host).Where(line => line.IsModal).ToArray();
            modals.Should().HaveCount(2);
            var owned = modals.Single(line => line.RecordText == ownedText);
            var scoped = modals.Single(line => line != owned);

            family.Read(host, owned).Should().Be(reading);
            Grammar.Engine.ReadLine<LineReading>(owned, host, out _).Should().Be(reading);
            family.Read(host, scoped).Should().BeNull();
            Grammar.Engine.ReadLine<LineReading>(scoped, host, out _).Should().BeNull();
            OracleTriggeredAbilityBinder.Bind(source, host, game.Alice).Should().ContainSingle();
        }
    }

    [Fact]
    public void ModalPartsKeepTheExactSourceOccurrence()
    {
        var family = new ModalTriggeredLineFamily();
        var card = Host(Paragraph);
        var other = Host(Paragraph);
        var printed = PrintedLines.Of(card)[1];
        family.Read(card, printed).Should().NotBeNull();
        family.Read(card, printed with { }).Should().BeNull();
        family.Read(card, LineSplitter.Lines(Paragraph)[0]).Should().BeNull();
        family.Read(other, printed).Should().BeNull();
        family.Read(card, ExileMode).Should().BeNull();
        family.Read(card, TreasureMode).Should().BeNull();
        card.OracleText = "Flying\n" + Paragraph;
        family.Read(card, printed).Should().BeNull();
        Grammar.Engine.ReadLine<LineReading>(printed, card, out _).Should().BeNull();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Atsushi, 2, 1)]
    public Task ExiledCardsKeepNormalPlayRulesThroughTheControllersNextTurn(int seats) => PlayExileMode(seats, strict: false);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AProductionCommanderGameAdmitsAndPlaysTheCard(int seats)
    {
        CardPlayability.RefusedIn([Atsushi], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        await PlayExileMode(seats, strict: true);
    }

    private static async Task PlayExileMode(int seats, bool strict)
    {
        var seat = new TestSeat(Deck: ["Goblin Piker", "Mountain", "Forest"], Commanders: ["Lathliss, Dragon Queen"]);
        var extra = Math.Max(seats, Table.RequestedSeats) == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: strict);
        if (game.Players.Count >= 4) Table.Count();
        var you = game.Players[^1];
        var opponent = game.Alice;
        var cards = you.Zones.Library.GetCards().Cast<Card>().ToArray();
        var source = game.Place(you, Atsushi, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "2RR");
        (await game.CastAsync(you, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);

        game.SetTurn(opponent);
        var removal = game.Place(opponent, "Flame Slash", ZoneType.Hand);
        game.AddMana(opponent, "R");
        (await game.CastAsync(opponent, removal, source)).Should().BeTrue();
        game.Script(you).QueueMode(0);
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Graveyard);
        you.Zones.Exile.GetCards().Should().Equal(cards.Take(2));
        you.Zones.Library.GetCards().Should().Equal(cards.Skip(2));
        TreasureCount(you).Should().Be(0);
        cards[0].RuntimeExileCastAllowedCaster.Should().BeSameAs(you);
        cards[1].RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(you);
        await game.BeginStepAsync(StepStateType.Cleanup);
        cards[0].RuntimeExileCastAllowedCaster.Should().BeSameAs(you);

        game.SetTurn(you, StepStateType.Upkeep, turn: 3);
        var cast = new PriorityAction.CastSpell(cards[0], [], AlternativeCost:
            new ExileCastAlternativeCost("from exile", cards[0].RuntimeExileCastCost!));
        var land = new PriorityAction.PlayLand(cards[1]);
        game.AddMana(you, "1R");
        (await game.ActAsync(you, cast)).Should().BeFalse("the grant observes normal creature timing");
        (await game.ActAsync(you, land)).Should().BeFalse("the grant observes normal land timing");
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        (await game.ActAsync(you, cast)).Should().BeFalse("the grant still requires paying the mana cost");
        game.AddMana(you, "1R");
        (await game.ActAsync(you, cast)).Should().BeTrue();
        await game.ResolveAsync();
        cards[0].Zone.Should().Be(ZoneType.Battlefield);
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            cards[1].RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(you);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you, turn: 3);
        cards[1].Zone.Should().Be(ZoneType.Exile);
        cards[1].RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        cards[1].RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    [Fact]
    [Validates(Atsushi, 2, 2)]
    public async Task TheChosenTreasureModeSurvivesNestedForksAndCreatesExactlyThree()
    {
        using var game = new TestGame(carol: new TestSeat(Deck: ["Mountain", "Forest"]));
        var you = game.Carol;
        var source = game.Place(you, Atsushi);
        var departed = source.Ref;
        var cards = you.Zones.Library.GetCards().ToArray();
        game.SetTurn(game.Alice);
        game.Leave(source, ZoneType.Graveyard);
        game.Script(you).QueueMode(1);
        SandboxGame? fork = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            trigger.Controller.Should().BeSameAs(you);
            var entry = game.Services.Stack.TopEntryId!.Value;
            trigger.SourceObjectOf(entry).Should().Be(departed);
            trigger.ModeOfEntry(entry)!.Value.Choice.Should().Equal(1);
            TreasureCount(you).Should().Be(0);
            you.Zones.Library.GetCards().Should().Equal(cards);
            fork = Fork(game.Game);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        TreasureCount(you).Should().Be(3);
        you.Zones.Exile.GetCards().Should().BeEmpty();
        var parent = Assert.IsType<SandboxGame>(fork);
        var child = Fork(parent.Game);
        foreach (var branch in new[] { child, parent })
        {
            var replica = branch.Game.Players.Single(player => player.Id == you.Id);
            branch.State.IsComplete.Should().BeTrue();
            TreasureCount(replica).Should().Be(0);
            using (branch.UncheckedDriver.Open()) await branch.UncheckedDriver.PriorityRoundAsync();
            TreasureCount(replica).Should().Be(3);
            replica.Zones.Exile.GetCards().Should().BeEmpty();
        }
        you.Zones.Library.GetCards().Should().Equal(cards);
        game.Players.Where(player => player != you).Select(TreasureCount).Should().OnlyContain(count => count == 0);
    }

    private static CardEntity Host(string oracle) => new()
    {
        Name = Atsushi, TypeLine = "Legendary Creature — Dragon Spirit", OracleText = oracle, Layout = "normal",
    };

    private static int TreasureCount(Player player) => player.Zones.Battlefield.GetCards().Count(card => card.Name == "Treasure Token");

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
}
