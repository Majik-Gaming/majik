using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Layers;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.AdditionalTriggerFiringsInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class AdditionalEntryTriggerFiringsInAGameTests
{
    internal const string Panharmonicon = "Panharmonicon";
    internal const string Yarok = "Yarok, the Desecrated";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APrintedEntryRuleDoublesLandfall(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var card = EmbeddedCardRepository.Shared.GetByName("Ancient Greenwarden")!;
        var family = new AdditionalTriggerFiringsFamily();
        var reading = PrintedLines.Of(card).Select(line => family.Read(card, line)).OfType<LineReading>().SingleOrDefault();
        Assert.NotNull(reading);
        Synthetic(game, game.Alice, family.Define(reading)!.Value.ToArray());
        Watch(game, TriggerDef.ObjectEnters.Landfall);

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();

        Assert.Equal(22, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGroupedTriggerUsesOnlyItsMatchingMembersAndEachRuleContributesOnce(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        Synthetic(game, game.Alice, RuleEffects.StaticBattlefieldTriggerCount(TriggerCountObjects.Land));
        Synthetic(game, game.Alice, RuleEffects.StaticBattlefieldTriggerCount(
            TriggerCountObjects.Artifact | TriggerCountObjects.Creature));
        Watch(game, new TriggerDef.ObjectEnters(TriggerPlayer.APlayer, ObjectFilter.Any, OneOrMore: true));

        // The first match is neither a land nor an artifact. Each later member supplies a different rule.
        Together(game, ZoneType.Battlefield, ["Glorious Anthem", "Forest", "Island", "Ornithopter"]);
        await game.ResolveAsync();
        Assert.Equal(23, game.Alice.LifeTotal);

        Watch(game, new TriggerDef.ObjectEnters(TriggerPlayer.APlayer, ObjectFilter.Is(CardType.Creature), OneOrMore: true));
        Together(game, ZoneType.Battlefield, ["Forest", "Ornithopter"]);
        await game.ResolveAsync();
        Assert.Equal(28, game.Alice.LifeTotal); // The creature-only trigger gets two. The all-permanent trigger gets three.
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task IndividualAndGroupedLandfallScaleWithTheirNaturalOccurrences(int lands)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(702));
        using var game = new TestGame(seed: 702);
        var watcher = Watch(game, TriggerDef.ObjectEnters.Landfall);
        Watch(game, TriggerDef.ObjectEnters.Landfall with { OneOrMore = true });

        var cause = new Events.CardMovedEvent(watcher, ZoneType.Hand, ZoneType.Battlefield);
        var trigger = Assert.Single(watcher.Abilities.OfType<TriggeredAbility>());
        var stamp = new TriggerSourceAtMove(watcher.Ref, game.Alice, null);
        ContinuousEffectsService.TriggerCountFor(trigger, cause, stamp);
        var fingerprint = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        var additions = 0;
        for (var i = 0; i < lands; i++)
            additions += ContinuousEffectsService.TriggerCountFor(trigger, cause, stamp).Additional;
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - bytes);
        Assert.Equal(0, additions);
        Assert.Equal(fingerprint, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));

        for (var i = 0; i < 2; i++)
            Synthetic(game, game.Alice, RuleEffects.StaticBattlefieldTriggerCount(TriggerCountObjects.Land));
        Together(game, ZoneType.Battlefield, Enumerable.Repeat("Forest", lands));
        Assert.Equal(3 * (lands + 1), game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(20 + 3 * (lands + 1), game.Alice.LifeTotal);
    }

    [Fact]
    public async Task LayeredLandAndItsOwnEntryAreSeenWhenTheRuleEntersTogether()
    {
        using var game = new TestGame();
        var warden = Hand(game, CardDefinition.Creature("New land rule", "", 2, 2)
            .WithAbility(RuleEffects.StaticBattlefieldTriggerCount(TriggerCountObjects.Land)));
        var land = Hand(game, CardDefinition.Creature("New land watcher", "", 2, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(1)))));
        var typeSource = Synthetic(game, game.Alice);
        var typeChange = ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
            new LayerPart.Type(TypeChange.Add(types: [CardType.Land])));
        game.Services.Effects.Register(new DefinedStaticEffect(typeChange, Layer.Type, typeSource));
        Move(game, ZoneType.Battlefield, [warden, land]);

        await game.ResolveAsync();

        Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));
        Assert.Equal(22, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task DepartingRuleAndWatcherUseThePreMoveBattlefield()
    {
        using var game = new TestGame();
        var rule = Synthetic(game, game.Alice, RuleEffects.StaticBattlefieldTriggerCount(
            TriggerCountObjects.Legendary | TriggerCountObjects.Artifact, includesDeparture: true));
        var watcher = Watch(game, new TriggerDef.ObjectLeaves(TriggerPlayer.APlayer, ObjectFilter.Any,
            DepartureEvent.Leaves, OneOrMore: true));
        var artifact = game.Place(game.Bob, "Sol Ring");
        Move(game, ZoneType.Graveyard, [rule, watcher, artifact]);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, rule.Zone);
        Assert.Equal(ZoneType.Graveyard, watcher.Zone);
        Assert.Equal(22, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task TheEntryRuleUsesTheControllersOfBothObjectsAndStopsOnAbilityLoss()
    {
        using var game = new TestGame();
        var rule = Synthetic(game, game.Alice, RuleEffects.StaticBattlefieldTriggerCount(
            TriggerCountObjects.Land | TriggerCountObjects.Bird, onlyYourMoves: true));
        rule.ChangeController(game.Bob);
        Synthetic(game, game.Bob, new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.APlayer, ObjectFilter.Any),
            new EffectDef.GainLife(new QuantityDef.Fixed(1))));
        game.Enter(game.Alice, "Forest");
        game.Enter(game.Bob, "Island");
        game.Enter(game.Bob, "Storm Crow");
        await game.ResolveAsync();
        Assert.Equal(25, game.Bob.LifeTotal);

        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(rule));
        game.Enter(game.Bob, "Forest");
        await game.ResolveAsync();
        Assert.Equal(26, game.Bob.LifeTotal);
    }

    // CR 603.10: an entry is judged on the board after the event, so a rule that left in it adds nothing.
    [Fact]
    public async Task ARuleThatLeavesAsTheLandEntersAddsNothing()
    {
        using var game = new TestGame();
        var yarok = game.Place(game.Alice, Yarok);
        Watch(game, TriggerDef.ObjectEnters.Landfall);
        Watch(game, TriggerDef.ObjectEnters.Landfall with { OneOrMore = true });
        var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new ZoneMove(yarok, ZoneType.Graveyard, game.Alice),
                new ZoneMove(land, ZoneType.Battlefield, game.Alice)]);

        Assert.Equal(ZoneType.Graveyard, yarok.Zone);
        await game.ResolveAsync();
        Assert.Equal(22, game.Alice.LifeTotal);
    }

    // CR 603.2d, 707.2: the cause is the object that enters, so a land creature makes Panharmonicon count for landfall.
    [Fact]
    public async Task ACopyAddsAFiringAndALandCreatureIsACauseForLandfall()
    {
        using var game = new TestGame();
        var original = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, Panharmonicon));
        Permanent copy;
        using (game.Game.EnterScope())
            copy = Assert.Single(Tokens.TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones));
        Watch(game, TriggerDef.ObjectEnters.Landfall);

        game.Enter(game.Alice, "Dryad Arbor");
        await game.ResolveAsync();
        Assert.Equal(23, game.Alice.LifeTotal);
        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.Equal(24, game.Alice.LifeTotal);

        copy.ChangeController(game.Bob);
        game.Leave(original, ZoneType.Exile);
        game.Enter(game.Alice, "Dryad Arbor");
        await game.ResolveAsync();
        Assert.Equal(25, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Panharmonicon, 1)]
    public async Task PanharmoniconIsCastAndAppliesToEachArtifactOrCreatureOnlyOnce(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        await PlayPanharmonicon();
    }

    internal static async Task PlayPanharmonicon()
    {
        using var game = Table.New();
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, Panharmonicon, ZoneType.Hand);
        Assert.Equal("{4}", card.ManaCost);
        Assert.True(CurrentCharacteristics.HasType(card, CardType.Artifact));
        game.AddMana(game.Alice, "3");
        Assert.False(await game.CastAsync(game.Alice, card));
        game.AddMana(game.Alice, "1");
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);

        Watch(game, new TriggerDef.ObjectEnters(TriggerPlayer.APlayer, ObjectFilter.Any));
        game.Enter(game.Bob, "Ornithopter");
        game.Enter(game.Bob, "Forest");
        await game.ResolveAsync();
        Assert.Equal(23, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Yarok, 1), Validates(Yarok, 2)]
    public async Task YarokIsCastDoublesLandfallAndKillsALargerBlockerWithLifelink(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        await PlayYarok();
    }

    internal static async Task PlayYarok()
    {
        using var game = Table.New();
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, Yarok, ZoneType.Hand);
        Assert.Equal("{2}{B}{G}{U}", card.ManaCost);
        game.AddMana(game.Alice, "2BGU");
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        var yarok = Assert.IsType<Creature>(card);
        Assert.Equal(ZoneType.Battlefield, yarok.Zone);
        Assert.Equal((3, 5), (yarok.GetEffectivePower(), yarok.GetEffectiveToughness()));
        Assert.True(yarok.HasEffectiveSupertype(CardSupertype.Legendary));
        Assert.True(CurrentCharacteristics.HasSubtype(yarok, CardSubtype.Elemental));
        Assert.True(CurrentCharacteristics.HasSubtype(yarok, CardSubtype.Horror));

        Watch(game, TriggerDef.ObjectEnters.Landfall);
        game.Enter(game.Alice, "Swamp");
        await game.ResolveAsync();
        Assert.Equal(22, game.Alice.LifeTotal);

        var blocker = (Creature)game.Place(game.Bob, "Rumbling Baloth");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var combat = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [yarok], (blocker, yarok));
        Assert.Empty(combat.Refused);
        Assert.Equal(3, combat.DealtBy(yarok, blocker));
        Assert.Equal(ZoneType.Graveyard, blocker.Zone);
        Assert.Equal(ZoneType.Battlefield, yarok.Zone);
        Assert.Equal(25, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothReleasedPermanentsGiveThreeFiringsInACompleteGame(int seats)
    {
        var opponent = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 7)]);
        using var game = new TestGame(alice: new(Deck: [.. Enumerable.Repeat("Ornithopter", 8)]),
            bob: opponent, carol: seats == 4 ? opponent : null, dave: seats == 4 ? opponent : null);
        game.Place(game.Alice, Yarok);
        game.Place(game.Alice, Panharmonicon);
        var watcher = game.Place(game.Alice, "Soul Warden");
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, context =>
            new PriorityAction.CastSpell(context.Self.Zones.Hand.CardsView.First(card => card.Name == "Ornithopter"), []));
        game.Script(game.Alice).QueueTriggerOrder(triggers => triggers.Reverse().ToArray());

        var result = await game.PlayFromStartAsync(game.Alice, turns: seats + 1).WaitAsync(HangGuard.Bound);

        Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.Name == "Ornithopter");
        Assert.Equal(3, fired.Where(e => ReferenceEquals(e.Ability.Source, watcher))
            .Select(e => e.Ability.Id).Distinct().Count());
        Assert.Equal(23, game.Alice.LifeTotal);
        Assert.Same(game.Alice, result.Winner);
    }

    [Fact]
    public async Task AModalLandfallChoosesSeparatelyAndCopyingOneFiringCreatesNoTrigger()
    {
        using var game = new TestGame();
        Synthetic(game, game.Alice, RuleEffects.StaticBattlefieldTriggerCount(TriggerCountObjects.Land));
        var modes = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("You gain 1 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(1))),
            new ModeDef("You gain 3 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(3)))));
        Synthetic(game, game.Alice, new TriggeredAbilityDef(TriggerDef.ObjectEnters.Landfall, modes));
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();

        game.Enter(game.Alice, "Forest");
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueMode(1);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context());
        var entries = game.Services.Stack.TargetableEntries().OfType<StackEntry>().ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal(new[] { 0, 1 }, entries.Select(entry =>
            Assert.Single(((TriggeredAbility)entry.Object).ModeOfEntry(entry.EntryId)?.Choice ?? [])));
        using (game.Game.EnterScope())
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, entries[1], game.Alice, game.Services.EventBus);
        Assert.Equal(2, fired.Count);

        await game.ResolveAsync();
        Assert.Equal(27, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task OneOfTwoLandfallFiringsCanBeDeclinedOnResolution()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ["Island", "Swamp"]));
        Synthetic(game, game.Alice, RuleEffects.StaticBattlefieldTriggerCount(TriggerCountObjects.Land));
        Synthetic(game, game.Alice, new TriggeredAbilityDef(TriggerDef.ObjectEnters.Landfall,
            new EffectDef.Draw(new QuantityDef.Fixed(1))) { Optional = true });
        game.Enter(game.Alice, "Forest");
        Assert.Equal(2, game.Services.Triggers.PendingCount);

        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal("Island", Assert.Single(game.Alice.Zones.Hand.CardsView).Name);
        Assert.Equal(1, game.Alice.Zones.Library.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FourSeatsKeepApnapOrderAndDropADepartingSeatsFirings(bool concede)
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var active = game.Players[3];
        game.SetTurn(active);
        Synthetic(game, game.Alice, RuleEffects.StaticBattlefieldTriggerCount(TriggerCountObjects.Land));
        foreach (var seat in game.Players)
            Synthetic(game, seat, new TriggeredAbilityDef(
                new TriggerDef.ObjectEnters(TriggerPlayer.APlayer, ObjectFilter.Is(CardType.Land)),
                new EffectDef.GainLife(new QuantityDef.Fixed(1))));
        Task? departure = null;
        if (concede)
            game.Script(game.Alice).QueueTriggerOrder(order =>
            {
                departure = game.Game.ConcedeWhenNextChecked(game.Alice);
                return order;
            });

        game.Enter(active, "Forest");
        Assert.Equal(5, game.Services.Triggers.PendingCount);
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(active,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context()));
        if (departure is not null) await departure.WaitAsync(HangGuard.Bound);

        var expected = concede ? new[] { active, game.Bob, game.Carol }
            : new[] { active, game.Alice, game.Alice, game.Bob, game.Carol };
        Assert.Equal(expected, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Select(ability => ability.Controller));
        Assert.Equal(concede, game.Alice.HasLost);
    }

    [Fact]
    public async Task ReplacementSuppressionAndFrequencyLimitsStillApply()
    {
        using var game = new TestGame();
        Synthetic(game, game.Alice, RuleEffects.StaticBattlefieldTriggerCount(TriggerCountObjects.Permanent));
        Watch(game, new TriggerDef.ObjectEnters(TriggerPlayer.APlayer, ObjectFilter.Is(CardType.Creature)));
        // The pool's current factory route does not wire the legacy suppression (majik#5310).
        var orb = game.Enter(game.Alice, CardData.Factories.TorporOrbFactory.Create(game.Alice, game.Services.Triggers,
            game.Services.EventBus));
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();

        game.Enter(game.Bob, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Empty(fired);
        game.Leave(orb, ZoneType.Exile);

        var source = Synthetic(game, game.Alice);
        var limited = new TriggeredAbility(source, game.Alice,
            Triggers.AfterZoneChange((move, _) => move.ToZone == ZoneType.Battlefield
                && CurrentCharacteristics.HasType(move.ArrivedCard, CardType.Land)))
        {
            OnceEachTurnLine = "Whenever a land enters, this ability triggers only once each turn.",
        };
        source.AddAbility(limited);
        game.Services.Triggers.RegisterTriggeredAbility(limited);
        var delayed = new DelayedTriggeredAbility(source, game.Alice,
            Triggers.AfterZoneChange((move, _) => move.ToZone == ZoneType.Battlefield), About.NoObject);
        game.Services.Triggers.RegisterTriggeredAbility(delayed);
        game.Script(game.Alice).QueueMode(0);
        Together(game, ZoneType.Battlefield, ["Forest", "Island"]);
        await game.ResolveAsync();
        Assert.Single(fired, e => ReferenceEquals(e.Ability, limited));
        Assert.Single(fired, e => ReferenceEquals(e.Ability, delayed));

        var ballista = game.Place(game.Alice, "Walking Ballista", ZoneType.Hand);
        game.AddMana(game.Alice, "2");
        game.Script(game.Alice).QueueX(1);
        game.SetTurn(game.Alice);
        Assert.True(await game.CastAsync(game.Alice, ballista));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, ballista.Zone);
        Assert.Equal(1, Assert.IsType<Creature>(ballista).GetEffectivePower());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCastTheLandfallPermanentAndOrderAllItsFirings(bool externalBot)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Yarok);
        game.Place(game.Alice, Panharmonicon);
        Synthetic(game, game.Alice, RuleEffects.StaticBattlefieldTriggerCount(TriggerCountObjects.Land));
        var other = Hand(game, CardDefinition.Creature("Other 3/3", "{3}{G}{G}", 3, 3)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null),
                new EffectDef.GainLife(new QuantityDef.Fixed(1)))));
        var sporemound = game.Place(game.Alice, "Sporemound", ZoneType.Hand);
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Forest");
        game.AddMana(game.Alice, "3GG");
        var context = game.Context();
        Assert.Equal(0, CastJudge.ExtraLandfallFirings(context, other));
        Assert.Equal(2, CastJudge.ExtraLandfallFirings(context, sporemound));
        IPlayerAgent bot = externalBot
            ? Majik.Bot.BotSeat.Create(game.Alice, "Default", 72)
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(context));
        Assert.Same(sporemound, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        game.Enter(game.Alice, "Forest");
        Assert.Equal(3, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(3, game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken));
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        Assert.Empty(game.Services.Stack.GetAll());
    }

    internal static Permanent Watch(TestGame game, TriggerDef trigger) =>
        Synthetic(game, game.Alice, new TriggeredAbilityDef(trigger, new EffectDef.GainLife(new QuantityDef.Fixed(1))));

    private static Card Hand(TestGame game, CardDefinition definition) =>
        game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);

    private static void Together(TestGame game, ZoneType destination, IEnumerable<string> names) =>
        Move(game, destination, names.Select(name => game.Place(game.Alice, name, ZoneType.Hand)));

    private static void Move(TestGame game, ZoneType destination, IEnumerable<ICard> cards)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. cards.Select(card => new ZoneMove(card, destination, card.Controller))]);
    }
}
