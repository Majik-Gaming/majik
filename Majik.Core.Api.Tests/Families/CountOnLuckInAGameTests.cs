using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CountOnLuckInAGameTests
{
    private const string Name = "Count on Luck";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = TriggeredLineFamily.UpkeepExilePlay;
    private const string Upkeep = "At the beginning of your upkeep, ";
    private const string ExileOne = "exile the top card of your library. You may play that card this turn";

    internal static async Task PlayReading(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Enchantment("Fixture Source", "");
        if (frame is not null) definition.WithAbility(frame);
        game.Place(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));
        await VerifyUpkeep(game, game.Alice);
    }

    internal static async Task VerifyUpkeep(TestGame game, Player you)
    {
        var libraries = game.Players.ToDictionary(player => player, player => player.Zones.Library.GetCards().ToArray());
        foreach (var opponent in game.Players.Where(player => player != you))
            await BeginUpkeep(game, opponent);
        foreach (var player in game.Players)
            player.Zones.Library.GetCards().Should().Equal(libraries[player]);

        await BeginUpkeep(game, you);

        var top = (Card)libraries[you][0];
        top.Zone.Should().Be(ZoneType.Exile);
        top.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(you);
        top.RuntimeExileCastAllowedCaster.Should().BeSameAs(you);
        foreach (var player in game.Players)
            player.Zones.Library.GetCards().Should().Equal(libraries[player].Skip(player == you ? 1 : 0));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task TheCurrentControllerExilesTheirOwnCard() =>
        TriggeredLineProofTests.Plays(Name, Variant.ControlChange);

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task OnlyTheThirdSeatsOwnUpkeepTriggers() =>
        TriggeredLineProofTests.Plays(Name, Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task TheTokenCopyTriggersForItsOwnController() =>
        TriggeredLineProofTests.Plays(Name, Variant.Copy);

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task AWaitingTriggerStillGrantsPermissionAfterItsSourceLeaves()
    {
        using var game = Table.New(deck: ["Mountain", "Forest"]);
        var source = Table.Of(game).Put(Name);
        var you = game.Alice;
        var top = (Card)you.Zones.Library.GetCards().First();
        game.Script(game.Bob).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.Services.Stack.GetAll().OfType<TriggeredAbility>().Should().ContainSingle()
                .Which.Source.Should().BeSameAs(source);
            top.Zone.Should().Be(ZoneType.Library);
            ScenarioKit.Leave(game, source, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });

        await BeginUpkeep(game, you);

        source.Zone.Should().Be(ZoneType.Graveyard);
        top.Zone.Should().Be(ZoneType.Exile);
        top.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(you);
        await game.BeginStepAsync(StepStateType.End);
        top.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(you);
        await game.BeginStepAsync(StepStateType.Cleanup);
        top.Zone.Should().Be(ZoneType.Exile);
        top.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        top.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task ACardMovedElsewhereGetsNoPermission()
    {
        using var game = Table.New(deck: ["Mountain", "Forest"]);
        Table.Of(game).Put(Name);
        var you = game.Alice;
        var cards = you.Zones.Library.GetCards().Cast<Card>().ToArray();
        game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == cards[0] && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Graveyard }));

        await BeginUpkeep(game, you);

        cards[0].Zone.Should().Be(ZoneType.Graveyard);
        cards[0].RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        cards[0].RuntimeExileCastAllowedCaster.Should().BeNull();
        you.Zones.Library.GetCards().Should().Equal(cards.Skip(1));
        you.Zones.Exile.GetCards().Should().BeEmpty();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ProductionCommanderGameAllowsNormalLandPlayAndPaidSpellCasting(int seats)
    {
        CardPlayability.RefusedIn([Name], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ["Mountain", "Goblin Piker"], Commanders: ["Lathliss, Dragon Queen"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var library = you.Zones.Library.GetCards().Cast<Card>().ToArray();
        var (land, creature) = (library[0], library[1]);
        var source = game.Place(you, Name, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "RRR");
        (await game.CastAsync(you, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);

        await BeginUpkeep(game, you, turn: 2);
        var playLand = new PriorityAction.PlayLand(land);
        (await game.ActAsync(you, playLand)).Should().BeFalse("land plays require a main phase");
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        (await game.ActAsync(you, playLand)).Should().BeTrue();
        land.Zone.Should().Be(ZoneType.Battlefield);
        creature.Zone.Should().Be(ZoneType.Library);

        await BeginUpkeep(game, you, turn: 3);
        creature.Zone.Should().Be(ZoneType.Exile);
        var cast = new PriorityAction.CastSpell(creature, [], AlternativeCost:
            new ExileCastAlternativeCost("from exile", creature.RuntimeExileCastCost!));
        game.AddMana(you, "1R");
        (await game.ActAsync(you, cast)).Should().BeFalse("creature spells require normal timing from exile");
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        (await game.ActAsync(you, cast)).Should().BeFalse("the permission still requires the mana cost");
        game.AddMana(you, "1R");
        (await game.ActAsync(you, cast)).Should().BeTrue();
        await game.ResolveAsync();
        creature.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(ExileOne, 1, ExilePlayExpiry.EndOfTurn)]
    [InlineData("exile the top two cards of your library. You may play those cards this turn", 2, ExilePlayExpiry.EndOfTurn)]
    [InlineData("exile the top card of your library. Until the end of your next turn, you may play that card", 1, ExilePlayExpiry.EndOfYourNextTurn)]
    [InlineData("exile the top two cards of your library. Until the end of your next turn, you may play those cards", 2, ExilePlayExpiry.EndOfYourNextTurn)]
    public void TheExactEffectReadsPrintsAndWrites(string effect, int count, ExilePlayExpiry expiry)
    {
        var line = Upkeep + effect + ".";
        var host = new CardEntity { Name = Name, TypeLine = "Enchantment", OracleText = line };
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, host, out _);
        var expected = new EffectDef.ExileTopForPlay(count) { Expiry = expiry };
        frame.Should().NotBeNull();
        frame!.Effect.Should().Be(expected);
        Grammar.Engine.Start().Render(NodeKind.Effect, frame.Effect).Should().Be(effect);
        var writer = new DefinitionSourceWriter(Name);
        var nextTurn = expiry == ExilePlayExpiry.EndOfYourNextTurn;
        var suffix = nextTurn ? " { Expiry = ExilePlayExpiry.EndOfYourNextTurn }" : "";
        frame.Effect.SourceIn(writer).Should().Be($"new EffectDef.ExileTopForPlay({count}){suffix}");
        writer.Namespaces.Contains("Majik.Core.Keywords").Should().Be(nextTurn);

        var family = new TriggeredLineFamily();
        family.Read(host, line).Should().NotBeNull();
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, Name).Should().NotBeNull();
    }

    [Theory]
    [InlineData("Mystic Arcanum \u2014 At the beginning of your end step, exile the top card of your library. "
        + "Until the end of your next turn, you may play that card.")]
    [InlineData(Upkeep + "if you control a creature with power 4 or greater, " + ExileOne + ".")]
    public void AdjacentTriggersAlsoHaveAWholeLineReaderAndWriter(string line)
    {
        var host = new CardEntity { Name = Name, TypeLine = "Enchantment", OracleText = line };
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, host, out _)!;
        frame.Should().NotBeNull();
        var family = new TriggeredLineFamily();
        family.Read(host, line).Should().NotBeNull();
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, Name).Should().NotBeNull();
    }

    [Theory]
    [InlineData(Upkeep + ExileOne + ". If you don't, draw a card.")]
    [InlineData(Upkeep + "exile the top card of each opponent's library. Until end of turn, you may cast spells from "
        + "among those exiled cards, and you may spend mana as though it were mana of any color to cast those spells.")]
    public void AConditionalRiderOrAnOpponentsLibraryIsNotTheSameInstruction(string line)
    {
        var host = new CardEntity { Name = Name, TypeLine = "Enchantment", OracleText = line };
        new TriggeredLineFamily().Read(host, line).Should().BeNull();
    }

    [Theory]
    [InlineData("Artifact — Spacecraft", "Station\n2+ | Flying\n", "")]
    [InlineData("Artifact", "Choose one —\n• ", "\n• Draw a card.")]
    public void AConditionalUpkeepParagraphCannotBindAnUnconditionalTrigger(string type, string prefix, string suffix)
    {
        var line = Upkeep + ExileOne + ".";
        var host = new CardEntity { Name = "Fixture Source", TypeLine = type, OracleText = prefix + line + suffix };
        new TriggeredLineFamily().Read(host, line).Should().BeNull();

        using var game = new TestGame();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Artifact(host.Name, "{2}").Build(), game.Alice));
        OracleTriggeredAbilityBinder.Bind(source, host, game.Alice).Should().BeEmpty();
    }

    private static Task BeginUpkeep(TestGame game, Player active, int turn = 1)
    {
        game.SetTurn(active, StepStateType.Untap, turn);
        return game.BeginStepAsync(StepStateType.Upkeep);
    }
}
