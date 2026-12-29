using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(PermanentAscendFamily.FamilyName, BlessedSubtypeBonusFamily.FamilyName)]
public sealed partial class TendershootDryadInAGameTests
{
    private const string Dryad = "Tendershoot Dryad";
    private const string Force = "Verdant Force";
    private const string TriggerFamily = "line." + TriggeredLineFamily.FamilyName;
    private const string Upkeep = EachUpkeepSaprolingPartition.Name;
    private static readonly TriggeredCreatureToken Saproling = new(1, 1, ManaColor.Green, CardSubtype.Saproling, Flying: false);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    // Only authored definitions receive proof credit. A legacy card with
    // the word in its Oracle data may still lack its own companion abilities.
    public static bool Selects(CardEntity card) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces.Any(face => face.Abilities
            .Any(ability => ability is Majik.Core.Layers.AbilityDef.Keyword { Name: "Ascend" })) == true;

    public static TheoryData<string> AscendantCards() => FamilyRegistry.LineFamily(PermanentAscendFamily.FamilyName).Cards();
    public static TheoryData<string> BlessedBonuses() => FamilyRegistry.LineFamily(BlessedSubtypeBonusFamily.FamilyName).Cards();
    public static TheoryData<LineReading> UpkeepReadings() => TriggeredPartitionGame.Readings(Upkeep);

    public static IPlaysLine LineGame => new CardLineGame(async (name, lines) =>
    {
        if (lines[0].Reading.Family == BlessedSubtypeBonusFamily.FamilyName)
            new TendershootDryadInAGameTests().EachBonusUsesTheCurrentControllerAndEffectiveSubtype(name);
        else
        {
            using var game = Table.New();
            await BlessingOnEntry(game, name, game.Alice, game.Players[^1]);
        }
    });

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(AscendantCards))]
    public async Task EveryAuthoredAscendGivesItsControllerTheBlessingOnEntry(string card)
    {
        using var game = new TestGame(carol: new());
        await BlessingOnEntry(game, card, game.Bob, game.Carol);
    }

    private static async Task BlessingOnEntry(TestGame game, string name, Player owner, Player arrivingFor)
    {
        var events = game.Record<GainedCitysBlessingEvent>();
        Fill(game, arrivingFor, 9);
        var source = (Permanent)game.Place(owner, name, ZoneType.Hand);
        Assert.False(arrivingFor.HasCitysBlessing);
        await game.Services.Zones.MoveCardAsync(source, ZoneType.Hand, ZoneType.Battlefield,
            new ResolutionContext(arrivingFor, null, game.Context(arrivingFor), []), arrivingFor);
        Assert.True(arrivingFor.HasCitysBlessing);
        Assert.False(owner.HasCitysBlessing);
        Assert.Same(arrivingFor, Assert.Single(events).Player);
        Assert.True(game.Services.Stack.IsEmpty);
        game.Leave(source, ZoneType.Exile);
        Assert.True(arrivingFor.HasCitysBlessing);
    }

    // CR 611.3a, 613.1f, 702.131d. The gain sees the complete battlefield.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StartingPlacementChecksAscendAfterJoiningLayers(bool suppressed)
    {
        using var game = new TestGame();
        var dress = suppressed ? game.Place(game.Bob, "Dress Down") : null;
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(TypeEffects.AddSubtype(bear, CardSubtype.Saproling));
        Fill(game, game.Alice, 8);
        var gains = new List<(int, int)>();
        game.Services.EventBus.Subscribe<GainedCitysBlessingEvent>(_ => gains.Add(Stats(bear)));
        game.Place(game.Alice, Dryad);
        if (dress is not null)
        {
            Assert.False(game.Alice.HasCitysBlessing);
            Assert.Empty(gains);
            game.Leave(dress, ZoneType.Graveyard);
        }
        Assert.True(game.Alice.HasCitysBlessing);
        Assert.Equal((4, 4), Assert.Single(gains));
    }

    // CR 613.1b, 613.1f, 702.131d. Changing control never interrupts suppression.
    [Theory]
    [InlineData("effect")]
    [InlineData("direct")]
    [InlineData("setup")]
    public void TransferringDressDownKeepsAscendSuppressedUntilItLeaves(string route)
    {
        using var game = new TestGame(carol: new());
        var dress = (Permanent)game.Place(game.Bob, "Dress Down");
        Fill(game, game.Alice, 9);
        game.Place(game.Alice, Dryad);
        var gains = game.Record<GainedCitysBlessingEvent>();
        Assert.False(game.Alice.HasCitysBlessing);
        switch (route)
        {
            case "effect": game.Services.Effects.Register(ControlEffects.Gain(dress, game.Carol)); break;
            case "direct": dress.ChangeController(game.Carol); break;
            case "setup": game.Place(game.Carol, dress); break;
        }
        Assert.Same(game.Carol, dress.Controller);
        Assert.False(game.Alice.HasCitysBlessing);
        Assert.Empty(gains);
        game.Leave(dress, ZoneType.Graveyard);
        Assert.Same(game.Alice, Assert.Single(gains).Player);
    }

    [Fact]
    public async Task TakingDryadAsTheTenthPermanentAppliesItsBonusBeforeTheGainEvent()
    {
        using var game = new TestGame();
        var dryad = game.Place(game.Bob, Dryad);
        Fill(game, game.Alice, 8);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(TypeEffects.AddSubtype(bear, CardSubtype.Saproling));
        var gains = new List<(int, int)>();
        game.Services.EventBus.Subscribe<GainedCitysBlessingEvent>(_ => gains.Add(Stats(bear)));
        await ScenarioKit.Cast(game, game.Alice, "Welcome to the Fold", "2UU", dryad);
        await game.ResolveAsync();
        Assert.Same(game.Alice, dryad.Controller);
        Assert.Equal((4, 4), Assert.Single(gains));
        Assert.Equal((4, 4), Stats(bear));
    }

    // CR 702.131b, 702.131c. Players gain and retain the designation independently.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(BlessedBonuses))]
    public void EachBonusUsesTheCurrentControllerAndEffectiveSubtype(string card)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, card);
        var ours = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var neutral = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var typed = TypeEffects.AddSubtype(ours, CardSubtype.Saproling);
        game.Services.Effects.Register(typed);
        game.Services.Effects.Register(TypeEffects.AddSubtype(other, CardSubtype.Saproling));
        Fill(game, game.Alice, 6);
        Stats(ours).Should().Be((2, 2));
        game.Place(game.Alice, "Forest");
        Stats(ours).Should().Be((4, 4));
        Stats(other).Should().Be((2, 2));
        Stats(neutral).Should().Be((2, 2));

        source.ChangeController(game.Bob);
        Stats(ours).Should().Be((2, 2));
        Fill(game, game.Bob, 8);
        Assert.True(game.Bob.HasCitysBlessing);
        Stats(other).Should().Be((4, 4));
        ours.ChangeController(game.Bob);
        Stats(ours).Should().Be((4, 4));
        game.Services.Effects.Unregister(typed);
        Stats(ours).Should().Be((2, 2));
        game.Leave(source, ZoneType.Exile);
        Assert.True(game.Bob.HasCitysBlessing);
        Stats(other).Should().Be((2, 2));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDeckBuiltDryadCreatesTheTenthPermanentDuringAnOpponentsUpkeep(int seats)
    {
        CardPlayability.RefusedIn([Dryad, Force], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Dryad, .. Enumerable.Repeat("Forest", 98)], Commanders: ["Bello, Bard of the Brambles"]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var source = (Permanent)you.Zones.Library.CardsView.Single(card => card.Name == Dryad);
        game.Services.Zones.MoveCard(source, ZoneType.Library, ZoneType.Hand);
        Fill(game, you, 8);
        game.AddMana(you, "4G");
        Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(9, you.Zones.Battlefield.Count);
        Assert.False(you.HasCitysBlessing);
        var events = game.Record<GainedCitysBlessingEvent>();
        (int Power, int Toughness)? beforeTheNextInstruction = null;
        game.Services.EventBus.Subscribe<GainedCitysBlessingEvent>(_ =>
            beforeTheNextInstruction = Stats(Assert.Single(Saprolings(you))));

        await BeginUpkeep(game, game.Alice);
        Assert.Same(you, Assert.Single(events).Player);
        Assert.Equal((3, 3), beforeTheNextInstruction);
        Assert.True(you.HasCitysBlessing);
        Assert.False(game.Alice.HasCitysBlessing);
        CheckTokens(you, 1, blessed: true);

        foreach (var active in game.Players.Skip(1)) await BeginUpkeep(game, active);
        CheckTokens(you, seats, blessed: true);
        foreach (var other in game.Players.Where(p => p != you)) CheckTokens(other, 0);
        Assert.Single(events);
    }

    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.ThreeSeats, Partition = Upkeep)]
    [ProvesFamily(TriggerFamily, Scenario.Copy, Partition = Upkeep)]
    public async Task CopyAndOriginalHaveSeparateFiringsDuringAThirdSeatsUpkeep()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Alice, Dryad);
        Fill(game, game.Bob, 9);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Bob, zones: game.Services.Zones));
        Assert.True(game.Bob.HasCitysBlessing);
        Assert.False(game.Alice.HasCitysBlessing);
        var firings = new List<(ObjectRef? Source, Player? Controller)>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
        {
            var firing = Assert.IsType<TriggeredAbility>(added.StackObject);
            firings.Add((firing.SourceObject, firing.ControllerWhenTriggered));
        });

        await BeginUpkeep(game, game.Carol);
        Assert.Equal(2, firings.Count);
        Assert.Contains((original.Ref, game.Alice), firings);
        Assert.Contains((copy.Ref, game.Bob), firings);
        CheckTokens(game.Alice, 1);
        CheckTokens(game.Bob, 1, blessed: true);
        CheckTokens(game.Carol, 0);
    }

    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.ControlChange, Partition = Upkeep)]
    [ProvesFamily(TriggerFamily, Scenario.LastKnownInformation, Partition = Upkeep)]
    public async Task ATransferredThenDepartedDryadDoesNotChangeItsAlreadyAnnouncedRecipient()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Dryad);
        source.ChangeController(game.Bob);
        var expected = source.Ref;
        game.Script(game.Carol).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Equal(expected, firing.SourceObject);
            Assert.Same(game.Bob, firing.ControllerWhenTriggered);
            source.ChangeController(game.Carol);
            game.Leave(source, ZoneType.Exile);
            return PriorityAction.Pass;
        });

        await BeginUpkeep(game, game.Carol);
        CheckTokens(game.Bob, 1);
        CheckTokens(game.Alice, 0);
        CheckTokens(game.Carol, 0);
        await BeginUpkeep(game, game.Bob);
        CheckTokens(game.Bob, 1);
    }

    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.Replacement, Partition = Upkeep)]
    public async Task ATokenReplacementCreatesTwoMatchingTokensAsOneInstruction()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Bob, Force);
        await ScenarioKit.PutReplacement(game, game.Bob, "Doubling Season");
        await BeginUpkeep(game, game.Carol);
        CheckTokens(game.Bob, 2);
        CheckTokens(game.Carol, 0);
    }

    [Fact]
    public void LosingTheAbilityPreventsAscensionUntilItReturnsEvenOnANoncreature()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Dryad);
        var lose = AbilityEffects.LoseAll(source);
        game.Services.Effects.Register(lose);
        Fill(game, game.Alice, 9);
        Assert.False(game.Alice.HasCitysBlessing);
        game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Enchantment));
        game.Services.Effects.Register(TypeEffects.NotACreature(source));
        Assert.False(source.IsEffectivelyCreature());
        Assert.False(game.Alice.HasCitysBlessing);
        game.Services.Effects.Unregister(lose);
        Assert.True(game.Alice.HasCitysBlessing);
    }

    [Theory]
    [InlineData("Other Saprolings you control get +2/+2 as long as you have the city's blessing.")]
    [InlineData("Saprolings you control get +2/+1 as long as you have the city's blessing.")]
    [InlineData("Saprolings you control get +2/+2 as long as an opponent has the city's blessing.")]
    [InlineData("Station — Saprolings you control get +2/+2 as long as you have the city's blessing.")]
    [InlineData("This creature has \"Saprolings you control get +2/+2 as long as you have the city's blessing.\"")]
    public void TheBonusReaderRejectsChangedRecipientsAmountsConditionsAndScope(string text)
    {
        var card = new CardEntity { Name = "Source", TypeLine = "Creature — Dryad", OracleText = text };
        var family = new BlessedSubtypeBonusFamily();
        Assert.Null(family.Read(card, text));
    }

    [Fact]
    public void SpellAscendIsOutsideThePermanentAbilityFamily()
    {
        var card = new CardEntity { Name = "Source", TypeLine = "Sorcery", OracleText = "Ascend" };
        Assert.Null(new PermanentAscendFamily().Read(card, "Ascend"));
    }

    [Fact]
    public void PrintedAscendWorksWithoutGivingAnIncompleteLegacyCardAdmission()
    {
        using var game = new TestGame();
        var ocelot = (Permanent)game.Place(game.Alice, "Ocelot Pride");
        Fill(game, game.Alice, 9);
        Assert.True(ocelot.HasEffectiveKeyword("Ascend"));
        Assert.True(game.Alice.HasCitysBlessing);
        foreach (var seats in new[] { 2, 4 })
            CardPlayability.RefusedIn(["Ocelot Pride"], EmbeddedCardRepository.Shared, seats).Should().NotBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaitingAndStackedUpkeepForksGainTheBlessingOnlyOnTheirOwnBoard(bool stacked)
    {
        using var live = new TestGame(carol: new(), dave: new());
        var you = live.Players[^1];
        var source = (Permanent)live.Place(you, Dryad);
        Fill(live, you, 8);
        live.SetTurn(live.Alice, StepStateType.Upkeep);
        live.Services.EventBus.Publish(new StepStartedEvent(StepStateType.Upkeep, live.Alice));
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var original = Firing(live.Game, stacked);
        var fork = Fork(live.Game);
        var child = Fork(fork.Game);
        var firing = Firing(child.Game, stacked);
        var recipient = child.Game.Players[^1];
        Assert.True(child.State.IsComplete);
        Assert.Equal((original.Id, original.SourceObject), (firing.Id, firing.SourceObject));
        Assert.Same(child.State.CardMap[source.InstanceId], firing.Source);
        Assert.Same(recipient, firing.ControllerWhenTriggered);

        using (child.UncheckedDriver.Open()) await child.UncheckedDriver.PriorityRoundAsync();
        CheckTokens(recipient, 1, blessed: true);
        Assert.True(recipient.HasCitysBlessing);
        Assert.False(you.HasCitysBlessing);
        Assert.False(fork.Game.Players[^1].HasCitysBlessing);
    }

    [Theory]
    [MemberData(nameof(UpkeepReadings))]
    [ProvesFamily(TriggerFamily, Scenario.Baseline, Partition = Upkeep)]
    public Task EverySupportedUpkeepCreatesOneSaproling(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    public async Task TheUpkeepProofRejectsMutationsToTimingAndTokens()
    {
        var family = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName);
        var reading = Assert.Single(family.LinesOf(Force)).Reading;
        var runner = ProofRunner.For(new TriggeredLineProof());
        var game = TriggeredPartitionGame.For(Upkeep)!;
        foreach (var line in game.Mutations(TriggeredLineProof.Line(reading).Replace(',', '^')))
            (await runner.Kills(reading, reading with { Parameters = Upkeep + ";" + line })).Should().BeTrue(line);
    }

    private sealed class SaprolingUpkeepGame : TriggeredPartitionGame
    {
        internal override string Id => Upkeep;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Upkeep witness", "", 2, 2);
            if (frame is not null) definition.WithAbility(frame);
            game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
            return Verify(game, game.Alice, game.Bob);
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            table.Put(card);
            return Verify(game, table.You, table.Foe);
        }

        private static async Task Verify(TestGame game, Player you, Player active)
        {
            await BeginUpkeep(game, active);
            CheckTokens(you, 1);
            CheckTokens(active, 0);
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("each upkeep", "your upkeep", StringComparison.Ordinal);
            yield return line.Replace("each upkeep", "each combat", StringComparison.Ordinal);
            yield return line.Replace("a 1/1", "two 1/1", StringComparison.Ordinal).Replace(" token.", " tokens.", StringComparison.Ordinal);
            yield return line.Replace("green", "red", StringComparison.Ordinal);
            yield return line.Replace("Saproling", "Elf", StringComparison.Ordinal);
        }
    }

    private static void Fill(TestGame game, Player seat, int count)
    {
        for (var i = 0; i < count; i++) game.Place(seat, "Forest");
    }

    private static Task BeginUpkeep(TestGame game, Player active)
    {
        game.SetTurn(active, StepStateType.Untap);
        return game.BeginStepAsync(StepStateType.Upkeep);
    }

    private static IEnumerable<Permanent> Saprolings(Player seat) => seat.Zones.Battlefield.CardsView.OfType<Permanent>()
        .Where(card => card.IsToken && card.GetEffectiveSubtypes().Contains(CardSubtype.Saproling));

    private static void CheckTokens(Player seat, int count, bool blessed = false) =>
        Saproling.Compare(seat, Saprolings(seat), count, blessed ? (3, 3) : (1, 1));

    private static (int Power, int Toughness) Stats(Permanent card) =>
        (card.GetEffectivePower(), card.GetEffectiveToughness());

    private static TriggeredAbility Firing(Majik.Core.Game.Game game, bool stacked) =>
        Assert.IsType<TriggeredAbility>(stacked ? game.Services.Stack.Top : Assert.Single(game.Services.Triggers.WaitingOrDelayed));

    private static SandboxGame Fork(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(131),
        _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
}
