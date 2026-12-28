using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "plays printed discover triggers")]
public sealed class TriggeredDiscoverInAGameTests
{
    private const string Data = "Data, Exploring Humanity";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Data_SeesTheSecondDrawOffTurnEvenWhenTheFirstPredatesIt(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Bob);
        var hit = Top(game, "Grizzly Bears");
        var land = Top(game, "Forest");
        for (var i = 0; i < 3; i++) Top(game, "Island");
        var draws = game.Record<CardDrawnEvent>();
        var completed = game.Record<KeywordActionEvent>();

        Draw(game, game.Alice, 1);
        PutGenerated(game, game.Alice, Data);
        game.Script(game.Alice).QueueYesNo(false);
        Draw(game, game.Alice, 2);
        await game.ResolveAsync();

        Assert.Equal(new[] { 1, 2, 3 }, draws.Select(draw => draw.Ordinal));
        var discovery = Assert.Single(completed);
        Assert.Equal(KeywordActionFamilies.Discover, discovery.Action);
        Assert.Equal(4, discovery.Amount);
        Assert.Equal(ZoneType.Hand, hit.Zone);
        Assert.Equal(ZoneType.Library, land.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    [InlineData(int.MaxValue)]
    public void ThePrintedAmountRoundTrips(int amount)
    {
        var line = $"Whenever you draw your second card each turn, discover {amount}.";
        var frame = Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(
            line, TriggeredLineFamily.Host("this creature"), out _));
        Assert.Equal(new EffectDef.Discover(new QuantityDef.Fixed(amount)), frame.Effect);
        Assert.Equal(line, Grammar.Engine.Start().Render(NodeKind.Ability, frame));
    }

    [Theory]
    [InlineData("Whenever you draw your second card each turn, discover 04.")]
    [InlineData("Whenever you draw your second card each turn, discover 2147483648.")]
    [InlineData("Whenever you draw your second card each turn, you may discover 4.")]
    [InlineData("Whenever you draw your second card each turn, discover 4, then draw a card.")]
    public void OnlyStandaloneFixedInstructionsOnProvedEventsAreAdmitted(string line) =>
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, TriggeredLineFamily.Host("this creature"), out _));

    [Theory]
    [InlineData("player-draws", "Whenever you draw your second card each turn")]
    [InlineData("self-entry", "When this creature enters")]
    [InlineData("self-death", "When this creature dies")]
    [InlineData("self-entry-or-attack", "Whenever this creature enters or attacks")]
    [InlineData("your-step", "At the beginning of your end step")]
    public async Task TheProductPlaysThePrintedAmountForTheController(string eventId, string head)
    {
        var proofs = new TriggerProductInAGameTests();
        proofs.ThePairIsInTheProductAndClaimed(eventId, head, "discover", "discover 12");
        await proofs.EachEventMakesTheInstructionHappenOnce(eventId, head, "discover", "discover 12");
        await proofs.TheControllerOfAStolenSourceGetsTheInstruction(eventId, head, "discover", "discover 12");
    }

    [Theory]
    [InlineData(false, "Grizzly Bears", true)]
    [InlineData(true, "Grizzly Bears", true)]
    [InlineData(false, "Wrath of God", false)]
    [InlineData(true, "Wrath of God", false)]
    [InlineData(false, "Swords to Plowshares", false)]
    [InlineData(true, "Swords to Plowshares", false)]
    public async Task BotsCastUsefulSpellsAndKeepOnesThatWouldHarmTheirBoard(bool client, string name, bool casts)
    {
        using var game = Seats(4);
        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        PutGenerated(game, game.Alice, Data);
        var hit = Top(game, name);
        Top(game, "Island");
        Top(game, "Island");
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        Draw(game, game.Alice, 2);
        await game.ResolveAsync();

        Assert.Equal(casts ? ZoneType.Battlefield : ZoneType.Hand, hit.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplacedDrawDoesNotAdvanceTheOrdinal(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Bob);
        PutGenerated(game, game.Alice, Data);
        var replacement = game.Place(game.Alice, "Pavel Chekov, First Posting");
        var hit = Top(game, "Grizzly Bears");
        Top(game, "Island");
        Top(game, "Island");
        Top(game, "Island");
        var draws = game.Record<CardDrawnEvent>();
        var completed = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueMode(0);

        using (game.Game.EnterScope())
            await Fx.DrawCardsAsync(game.Alice, 2, new ResolutionContext(game.Alice, null, game.Context(), []));
        await game.ResolveAsync();
        Assert.Equal(1, Assert.Single(draws).Ordinal);
        Assert.Empty(completed);

        game.Leave(replacement, ZoneType.Exile);
        game.Script(game.Alice).QueueYesNo(false);
        Draw(game, game.Alice, 1);
        await game.ResolveAsync();
        Assert.Equal(new[] { 1, 2 }, draws.Select(draw => draw.Ordinal));
        Assert.Same(hit, Assert.Single(Assert.Single(completed).Objects));
        Assert.Equal(ZoneType.Hand, hit.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task ADiscoveryExilesAndBottomsEachMissOnce(int misses)
    {
        using var game = Seats(2);
        game.SetTurn(game.Bob);
        PutGenerated(game, game.Alice, Data);
        for (var i = 0; i < misses; i++) Top(game, "Forest");
        Top(game, "Island");
        Top(game, "Island");
        var moves = game.Record<CardMovedEvent>();
        var completed = game.Record<KeywordActionEvent>();

        Draw(game, game.Alice, 2);
        await game.ResolveAsync();

        Assert.Equal(misses, moves.Count(move => move is { FromZone: ZoneType.Library, ToZone: ZoneType.Exile }));
        Assert.Equal(misses, moves.Count(move => move is { FromZone: ZoneType.Exile, ToZone: ZoneType.Library }));
        Assert.Equal(misses, game.Alice.Zones.Library.Count);
        Assert.Single(completed);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopiedDiscoveryFindsAnotherDiscovererWhileTheOriginalWaits(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Bob);
        var data = PutGenerated(game, game.Alice, Data);
        var last = Top(game, "Ornithopter");
        var bears = Top(game, "Grizzly Bears");
        var tooExpensiveForAppraiser = Top(game, "Hill Giant");
        var appraiser = Top(game, "Geological Appraiser");
        Top(game, "Island");
        Top(game, "Island");
        var completed = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(false);

        Draw(game, game.Alice, 2);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Bob);
        var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
        Assert.NotNull(OntoTheStack.TryCopyTrigger(game.Services.Stack, original, game.Alice, game.Services.EventBus));
        game.Leave(data, ZoneType.Exile);
        game.MoveOntoBattlefield(game.Bob, data);
        await game.ResolveAsync();

        Assert.Equal(new[] { 4, 3, 4 }, completed.Select(entry => entry.Amount));
        Assert.Equal(new[] { appraiser, bears, last }, completed.Select(entry => Assert.Single(entry.Objects)));
        Assert.All(completed, entry => Assert.Same(game.Alice, entry.Player));
        Assert.Equal(ZoneType.Battlefield, appraiser.Zone);
        Assert.Equal(ZoneType.Library, tooExpensiveForAppraiser.Zone);
        Assert.Same(game.Bob, data.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DiscoveryEntersAndAttacksAfterItsPrintedStationThreshold(int seats)
    {
        using var game = Seats(seats);
        var attack = Top(game, "Ornithopter");
        Top(game, "Island");
        var entry = Top(game, "Grizzly Bears");
        var completed = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(false);

        var ship = (Permanent)game.Enter(game.Alice, "U.S.S. Discovery, at Black Alert");
        await game.ResolveAsync();
        Assert.False(ship.IsEffectivelyCreature());
        Assert.Same(entry, Assert.Single(Assert.Single(completed).Objects));

        var payer = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(ship.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
        Assert.True(payer.IsTapped);
        Assert.Equal(6, ship.Counters.Count(CounterType.Charge));
        Assert.True(ship.HasEffectiveKeyword("Flying"));
        Assert.Equal((5, 5), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));

        ship.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(ship, game.Bob)]));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(new[] { entry, attack }, completed.Select(firing => Assert.Single(firing.Objects)));
        Assert.All(completed, firing => Assert.Equal(5, firing.Amount));
    }

    [Fact]
    public async Task PhasedDataMissesTheDrawButAWaitingFiringOutlivesPhasing()
    {
        using var game = Seats(4);
        var data = (Permanent)PutGenerated(game, game.Alice, Data);
        var hit = Top(game, "Grizzly Bears");
        for (var i = 0; i < 4; i++) Top(game, "Island");
        var completed = game.Record<KeywordActionEvent>();

        data.SetPhasedStatus(new(game.Alice.Id));
        Draw(game, game.Alice, 2);
        data.SetPhasedStatus(null);
        await game.ResolveAsync();
        Assert.Empty(completed);

        game.Place(game.Bob, "Forest", ZoneType.Library);
        await game.RunTurnAsync(game.Bob);
        Draw(game, game.Alice, 2);
        data.SetPhasedStatus(new(game.Alice.Id));
        game.Script(game.Alice).QueueYesNo(false);
        await game.ResolveAsync();
        Assert.Same(hit, Assert.Single(Assert.Single(completed).Objects));
    }

    // CR 118.12, 608.2c: the payment comes first, and the free cast is a choice of its own.
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task APaidInstructionDiscoversOnceItIsPaid(int seats, bool pays, bool casts)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        var source = PutFixture(game, CardDefinition.Creature("Fixture Source", "", 2, 2),
            "When this creature dies", "you may pay {4}. If you do, discover 4");
        var lands = Enumerable.Range(0, 4).Select(_ => (Permanent)game.Place(game.Alice, "Forest")).ToArray();
        var hit = Top(game, "Grizzly Bears");
        var completed = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueYesNo(pays);
        if (pays) game.Script(game.Alice).QueueYesNo(casts);

        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(pays ? 1 : 0, completed.Count);
        Assert.Equal(pays ? 4 : 0, lands.Count(land => land.IsTapped));
        Assert.Equal(!pays ? ZoneType.Library : casts ? ZoneType.Battlefield : ZoneType.Hand, hit.Zone);
    }

    // CR 608.2c, 608.2h: only one of the two discoveries happens, the second with two lands.
    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 2)]
    [InlineData(4, 0)]
    [InlineData(4, 2)]
    public async Task AnInsteadInstructionDiscoversTheOneAmount(int seats, int lands)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        var low = Top(game, "Gray Ogre");
        var high = Top(game, "Air Elemental");
        for (var i = 0; i < lands; i++) game.Place(game.Alice, "Forest");
        var completed = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueYesNo(false);
        var source = (Card)DefinitionBuild.Build(Fixture(CardDefinition.Creature("Fixture Source", "", 2, 2),
            "When this creature enters", "discover 3. If you control two or more lands, discover 5 instead").Build(), game.Alice);

        game.Enter(game.Alice, source);
        await game.ResolveAsync();

        Assert.Equal(lands >= 2 ? 5 : 3, Assert.Single(completed).Amount);
        Assert.Equal(ZoneType.Hand, (lands >= 2 ? high : low).Zone);
        Assert.Equal(ZoneType.Library, (lands >= 2 ? low : high).Zone);
    }

    // CR 104.4b, 701.57a: the free spell triggers the ability again. Each cast is a choice and takes a card out of the
    // library, so the chain ends.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADiscoveryAfterEachCastEndsWithTheLibrary(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        PutFixture(game, CardDefinition.Enchantment("Fixture Source", ""), "Whenever you cast a spell", "discover 3");
        for (var i = 0; i < 4; i++) Top(game, "Forest");
        var hits = Enumerable.Range(0, 3).Select(_ => Top(game, "Ornithopter")).ToArray();
        var spell = (Card)game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var completed = game.Record<KeywordActionEvent>();
        for (var i = 0; i < 3; i++) game.Script(game.Alice).QueueYesNo(true);

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(4, completed.Count);
        Assert.All(hits, hit => Assert.Equal(ZoneType.Battlefield, hit.Zone));
        Assert.Equal(4, game.Alice.Zones.Library.Count);
    }

    // CR 118.12, 302.6, 508.1f: two untapped artifacts and/or creatures pay, summoning-sick ones included. A permanent
    // that is both counts once. The attacking Caparocti is tapped unless it has vigilance.
    [Theory]
    [InlineData(2, "Grizzly Bears|Sol Ring", true, true)]
    [InlineData(4, "Grizzly Bears|Sol Ring", true, true)]
    [InlineData(2, "Grizzly Bears|Sol Ring", false, false)]
    [InlineData(4, "Grizzly Bears|Grizzly Bears", true, true)]
    [InlineData(2, "Sol Ring|Mind Stone", true, true)]
    [InlineData(2, "Ornithopter|Forest", true, false)]
    [InlineData(2, "Brave the Sands|Ornithopter", true, true)]
    [InlineData(4, "Brave the Sands|Ornithopter", true, true)]
    public async Task CaparoctisAttackPaysWithTwoUntappedArtifactsOrCreatures(int seats, string board, bool pays, bool discovers)
    {
        using var game = Seats(seats);
        var hit = Top(game, "Gray Ogre");
        var passed = Top(game, "Hill Giant");
        Top(game, "Island");
        var source = (Permanent)PutGenerated(game, game.Alice, "Caparocti Sunborn");
        var others = board.Split('|').Select(name => (Permanent)game.Place(game.Alice, name)).ToArray();
        var completed = game.Record<KeywordActionEvent>();
        source.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        if (board != "Ornithopter|Forest") game.Script(game.Alice).QueueYesNo(pays);
        if (discovers) game.Script(game.Alice).QueueYesNo(false);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(discovers ? 1 : 0, completed.Count);
        Assert.Equal(discovers ? ZoneType.Hand : ZoneType.Library, hit.Zone);
        Assert.Equal(ZoneType.Library, passed.Zone);
        var payers = others.Append(source)
            .Where(permanent => permanent.Name is not ("Forest" or "Brave the Sands")).ToArray();
        // The attacker without vigilance is tapped by its attack and pays nothing (CR 508.1f).
        var vigilant = board.StartsWith("Brave the Sands", StringComparison.Ordinal);
        Assert.Equal(discovers ? vigilant ? 2 : 3 : 1, payers.Count(permanent => permanent.IsTapped));
        Assert.DoesNotContain(others, permanent => permanent.Name == "Forest" && permanent.IsTapped);
    }

    private static CardDefinitionBuilder Fixture(CardDefinitionBuilder card, string head, string words) =>
        card.WithAbility(TriggerProductGame.Frame(head, words));

    private static Permanent PutFixture(TestGame game, CardDefinitionBuilder card, string head, string words) =>
        (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(Fixture(card, head, words).Build(), game.Alice));

    private static TestGame Seats(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static Card PutGenerated(TestGame game, Player owner, string name, ZoneType zone = ZoneType.Battlefield)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.Generate(printed).Card;
        Assert.NotNull(generated);
        return game.Place(owner, (Card)DefinitionBuild.Build(generated.Definition, owner), zone);
    }

    private static Card Top(TestGame game, string name)
    {
        var card = game.Place(game.Alice, name, ZoneType.Library);
        game.Alice.Zones.Library.RemoveCard(card);
        game.Alice.Zones.Library.InsertCardAt(0, card);
        return card;
    }

    private static void Draw(TestGame game, Player player, int count)
    {
        using var scope = game.Game.EnterScope();
        Assert.Equal(count, Fx.DrawCardsForTests(player, count).Count);
    }
}
