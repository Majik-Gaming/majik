using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class EventCounterGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AscendancyCountersTheCreaturesPresentAtResolution(int seats)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var earlier = (Permanent)game.Place(you, "Grizzly Bears");
        var theirs = game.Players.Skip(1).Select(player => (Permanent)game.Place(player, "Grizzly Bears")).ToArray();
        var definition = CardDefinition.Enchantment("Abzan Ascendancy", "")
            .WithAbility(TriggeredLineFamily.PrintedFrame("Abzan Ascendancy", 1).Value).Build();
        game.Enter(you, DefinitionBuild.Build(definition, you));
        var later = (Permanent)game.Enter(you, "Hill Giant");

        await game.ResolveAsync();

        Assert.Equal(1, earlier.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, later.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.All(theirs, creature => Assert.Equal(0, creature.Counters.Count(CounterType.PlusOnePlusOne)));
        var afterwards = (Permanent)game.Enter(you, "Grizzly Bears");
        Assert.Equal(0, afterwards.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, true, false)]
    [InlineData(4, false, true)]
    public async Task TwoAlliesEnteringTogetherOfferTwoChoicesForTheOriginalSource(int seats, bool leaves, bool stolen)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var definition = CardDefinition.Creature("Hada Freeblade", "", 0, 1).WithSubtype(CardSubtype.Ally)
            .WithAbility(TriggeredLineFamily.PrintedFrame("Hada Freeblade", 1).Value).Build();
        var source = (Permanent)game.Place(you, DefinitionBuild.Build(definition, you));
        var ally = CardDefinition.Creature("Fixture Ally", "", 2, 2).WithSubtype(CardSubtype.Ally).Build();
        var first = game.Place(you, DefinitionBuild.Build(ally, you), ZoneType.Hand);
        var second = game.Place(you, DefinitionBuild.Build(ally, you), ZoneType.Hand);

        using (game.Game.EnterScope())
        using (game.Services.Zones.Simultaneously())
        {
            game.Services.Zones.MoveCard(first, ZoneType.Hand, ZoneType.Battlefield, you);
            game.Services.Zones.MoveCard(second, ZoneType.Hand, ZoneType.Battlefield, you);
        }

        Assert.Equal(2, game.Services.Triggers.PendingCount);
        game.Leave(first, ZoneType.Exile);
        Assert.Empty(game.Script(you).YesNoAsked);
        if (leaves)
        {
            game.Leave(source, ZoneType.Exile);
        }
        else
        {
            game.Script(you).QueueYesNo(true);
            game.Script(you).QueueYesNo(false);
            // CR 113.7a, 603.3a: the same object can change controller after it has triggered.
            if (stolen) source.ChangeController(game.Bob);
        }
        await game.ResolveAsync();

        Assert.Equal(leaves ? 0 : 2, game.Script(you).YesNoAsked.Count);
        Assert.Empty(game.Script(game.Bob).YesNoAsked);
        Assert.Equal(leaves ? 0 : 1, Count(source));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoLifelinkersGiveTwoCountersToEachCreature(int seats)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var you = game.Alice;
        var definition = CardDefinition.Creature("Archangel of Thune", "", 3, 4)
            .WithAbility(TriggeredLineFamily.PrintedFrame("Archangel of Thune", 3).Value).Build();
        var source = (Permanent)game.Place(you, DefinitionBuild.Build(definition, you));
        var first = (Creature)game.Place(you, "Child of Night");
        var second = (Creature)game.Place(you, "Child of Night");
        game.Script(you).QueueAttackers(new CombatPlan([
            new AttackerDeclaration(first, game.Bob), new AttackerDeclaration(second, game.Bob),
        ]));
        var gains = game.Record<LifeChangedEvent>();
        var life = you.LifeTotal;

        await game.RunTurnAsync(you);

        Assert.Equal(life + 4, you.LifeTotal);
        Assert.Equal(2, gains.Count(change => change.Player == you));
        Assert.All(new[] { source, first, second }, creature => Assert.Equal(2, Count(creature)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachOtherExcludesOnlyTheSourceThatTriggered(int seats)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var definition = CardDefinition.Creature("Ridgescale Tusker", "", 5, 5)
            .WithAbility(TriggeredLineFamily.PrintedFrame("Ridgescale Tusker", 1).Value).Build();
        var other = (Permanent)game.Place(you, "Grizzly Bears");
        var source = (Permanent)game.Enter(you, DefinitionBuild.Build(definition, you));
        var old = source.Ref;
        using (game.Game.EnterScope())
        {
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(you,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
            game.Leave(source, ZoneType.Exile);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, you);
        }

        Assert.NotEqual(old, source.Ref);
        Assert.Equal(1, game.Services.Triggers.PendingCount);

        await game.ResolveAsync();

        Assert.Equal(2, Count(other));
        Assert.Equal(1, Count(source));
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(1, 3)]
    public async Task AGroupPlacementUsesEachObjectsCounterReplacements(int order, int expected)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var first = (Permanent)game.Place(you, "Grizzly Bears");
        var second = (Permanent)game.Place(you, "Hill Giant");
        var prevented = (Permanent)game.Place(you, "Grizzly Bears");
        await ScenarioKit.PutReplacement(game, you, "Hardened Scales");
        await ScenarioKit.PutReplacement(game, you, "Doubling Season");
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == prevented, (intent, _) => intent with { Amount = 0 }));
        for (var i = 0; i < 2; i++) game.Script(you).QueueReplacementOrder(order);
        for (var i = 0; i < 2; i++) game.Script(you).QueueReplacementOrder(2);
        var definition = CardDefinition.Enchantment("Abzan Ascendancy", "")
            .WithAbility(TriggeredLineFamily.PrintedFrame("Abzan Ascendancy", 1).Value).Build();
        game.Enter(you, DefinitionBuild.Build(definition, you));

        await game.ResolveAsync();

        Assert.Equal(expected, Count(first));
        Assert.Equal(expected, Count(second));
        Assert.Equal(0, Count(prevented));
    }


    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACounterTargetIsChosenBeforeResolutionAndMustStayLegal(int seats)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var definition = CardDefinition.Creature("Lyla, Holographic Assistant", "", 2, 2)
            .WithAbility(TriggeredLineFamily.PrintedFrame("Lyla, Holographic Assistant", 1).Value).Build();
        var source = game.Place(you, DefinitionBuild.Build(definition, you));
        var chosen = (Permanent)game.Place(you, "Grizzly Bears");
        var reserve = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.Place(you, "Forest", ZoneType.Library);
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal((1, 1), (request.MinTargets, request.MaxTargets));
            Assert.Contains(source, request.LegalCandidates);
            Assert.Contains(reserve, request.LegalCandidates);
            return [chosen];
        };

        using (game.Game.EnterScope())
        {
            Majik.Core.Primitives.Fx.DrawCardsForTests(you, 1);
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(you,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        }
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        game.Leave(chosen, ZoneType.Exile);

        await game.ResolveAsync();

        Assert.Equal(0, Count(chosen));
        Assert.Equal(0, Count(reserve));
    }

    [Theory]
    [InlineData("Whenever you gain life, put a +1/+1 counter on each creature you control and it gains haste.")]
    [InlineData("Whenever another creature enters, you may put a +1/+1 counter on it and draw a card.")]
    [InlineData("Whenever you draw a card, put a +1/+1 counter on target creature with an unknown rider.")]
    public void AnUnknownRiderIsRefused(string words) =>
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(words, TriggeredLineFamily.Host("this creature"), out _));


    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCounterTriggerWatchesOnlyItsControllersEnchantmentSpells(int seats)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var source = game.Place(you, "Generous Visitor");
        var creature = (Permanent)game.Place(you, "Grizzly Bears");
        var opponent = (Permanent)game.Place(game.Bob, "Hill Giant");
        var noncreature = game.Place(you, "Forest");
        Assert.Single(source.Abilities.OfType<TriggeredAbility>());
        Assert.Equal("{G}", source.ManaCost);
        Assert.True(source.HasSubtype(CardSubtype.Spirit));
        Assert.Equal(1, ((Permanent)source).GetEffectivePower());
        Assert.Equal(1, ((Permanent)source).GetEffectiveToughness());
        game.Script(you).OtherTargets = request =>
        {
            Assert.Contains(creature, request.LegalCandidates);
            Assert.Contains(opponent, request.LegalCandidates);
            Assert.DoesNotContain(noncreature, request.LegalCandidates);
            return [creature];
        };

        async Task Cast(Player caster, string name, string mana, params object[] targets)
        {
            game.SetTurn(caster);
            game.AddMana(caster, mana);
            Assert.True(await game.CastAsync(caster, game.Place(caster, name, ZoneType.Hand), targets));
            await game.ResolveAsync();
        }

        await Cast(game.Bob, "Honor of the Pure", "1W");
        await Cast(you, "Grizzly Bears", "1G");
        Assert.Equal(0, Count(creature));

        await Cast(you, "Honor of the Pure", "1W");
        Assert.Equal(1, Count(creature));
        await Cast(you, "Rancor", "G", creature);

        Assert.Equal(2, Count(creature));
        Assert.Equal(0, Count(opponent));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsPlaceTheCounterOnTheirBestCreature(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var fixture = CardDefinition.Creature("Lyla, Holographic Assistant", "", 2, 2)
            .WithAbility(TriggeredLineFamily.PrintedFrame("Lyla, Holographic Assistant", 1).Value).Build();
        game.Place(you, DefinitionBuild.Build(fixture, you));
        var small = (Permanent)game.Place(you, "Grizzly Bears");
        var large = (Permanent)game.Place(you, "Hill Giant");
        var enemy = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        game.Place(you, "Forest", ZoneType.Library);
        game.SetAgent(you, client ? new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent());

        using (game.Game.EnterScope()) Majik.Core.Primitives.Fx.DrawCardsForTests(you, 1);
        await game.ResolveAsync();

        Assert.Equal(0, Count(small));
        Assert.Equal(1, Count(large));
        Assert.Equal(0, Count(enemy));
    }


    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task EachUpkeepConditionIsRecheckedBeforeOfferingItsCounter(int seats, bool removeBlack)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Bloodhall Ooze");
        var black = game.Place(you, "Child of Night");
        var green = game.Place(you, "Grizzly Bears");
        game.SetTurn(you);
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, view =>
        {
            Assert.Equal(2, view.Stack.GetAll().OfType<TriggeredAbility>().Count(ability => ability.Source == source));
            game.Leave(removeBlack ? black : green, ZoneType.Exile);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Single(game.Script(you).YesNoAsked);
        Assert.Equal(1, Count(source));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task GroupPlacementOffersOneCounterEventPerRecipient(int bodies)
    {
        using var game = new TestGame();
        var you = game.Alice;
        for (var i = 0; i < bodies; i++) game.Place(you, "Grizzly Bears");
        var opposing = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var visited = 0;
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (_, _) =>
            {
                visited++;
                return false;
            }, (placement, _) => placement));
        var placements = game.Record<CounterAddedEvent>();
        game.Enter(you, "Abzan Ascendancy");

        await game.ResolveAsync();

        Assert.Equal(bodies, visited);
        Assert.Equal(bodies, placements.Count);
        Assert.Equal(bodies, placements.Select(placement => placement.Target).Distinct().Count());
        Assert.Equal(0, Count(opposing));
    }

    internal static async Task<bool?> Asked(CardEntity card, string line)
    {
        if (!line.Contains("you may put ", StringComparison.Ordinal)
            || NamedCardFactory.DeclaredDefinitionOf(card.Name) is null
            || new TriggeredLineFamily().Read(card, line) is not { } reading
            || TriggeredLineFamily.FrameOn(card, reading) is not { Optional: true, OptionalCastCounters: null } frame
            || !ControlledCreatureGroupCountersRow.IsPlacement(frame.Effect)) return null;

        using var game = Table.New(deck: ScenarioKit.Library);
        var table = Table.Of(game);
        var found = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card.Name);
        var selected = found.Single(item => item.Reading == reading);
        TriggeredLineProofTests.IsolatePrintedTrigger(game, selected, found);
        var words = TriggeredWords.Of(TriggeredLineProof.Line(reading));
        if (frame.When is TriggerDef.SelfCycles)
        {
            // CR 702.29c: the optional trigger starts with a card cycled from hand, including instant and sorcery cards.
            var cycler = game.Place(table.You, card.Name, ZoneType.Hand);
            await TriggeredLineGames.PlayCycling(game, table.You, table.Foe, words, cycler);
        }
        else if (frame.When is TriggerDef.ObjectLeaves)
            await TriggeredLineGames.PlayDeaths(game, table.You, words, table.Put(card.Name));
        else
            await TriggeredLineGames.Play(game, table.You, table.Foe, words,
                words.EntersItself ? () => TriggeredLineProofTests.Entry(game, table, card.Name) : null,
                words.EntersItself ? null : table.Put(card.Name));
        return game.Script(table.You).YesNoAsked.Count > 0;
    }

    internal static bool MatchesPrintedName(Permanent permanent, ref string subject)
    {
        const string named = " named ";
        var at = subject.IndexOf(named, StringComparison.Ordinal);
        if (at < 0) return true;
        var name = subject[(at + named.Length)..];
        subject = subject[..at];
        return permanent.Name == name;
    }

    internal static void ArrangeGroup(TestGame game, Player you, TriggeredWords words)
    {
        if (!IsCounterGroup(words)) return;
        var definition = GroupCreature(words.Subject, "Fixture Counter Recipient", "{W}", 2, 4);
        foreach (var player in game.Players)
        {
            var recipient = (Permanent)game.Place(player, DefinitionBuild.Build(definition.Build(), player));
            if (AlreadyHasCounter(words.Subject)) recipient.Counters.Add(CounterType.PlusOnePlusOne, 1);
        }
    }

    // Make the source otherwise eligible, so omitting "other" has an observable effect (CR 109.5, 608.2h).
    internal static CardDefinitionBuilder SourceDefinition(TriggeredWords words, string cost, int power)
    {
        const string source = "Fixture Source";
        if (!IsCounterGroup(words) || !words.Subject.StartsWith("each other ", StringComparison.Ordinal))
            return CardDefinition.Creature(source, cost, power, 8);
        var definition = GroupCreature(words.Subject, source, cost, power, 8);
        if (AlreadyHasCounter(words.Subject))
            definition.WithAbility(new OwnEntryCountersDef(CounterType.PlusOnePlusOne, new QuantityDef.Fixed(1)));
        return definition;
    }

    private static bool IsCounterGroup(TriggeredWords words) =>
        words.Counter == CounterType.PlusOnePlusOne && words.Subject.StartsWith("each ", StringComparison.Ordinal);

    private static bool AlreadyHasCounter(string subject) => subject.Contains("with a +1/+1 counter", StringComparison.Ordinal);

    private static CardDefinitionBuilder GroupCreature(string subject, string fallback, string cost, int power, int toughness)
    {
        const string named = " named ";
        var at = subject.IndexOf(named, StringComparison.Ordinal);
        var name = at < 0 ? fallback : subject[(at + named.Length)..];
        var definition = CardDefinition.Creature(name,
            subject.Contains(" white ", StringComparison.Ordinal) ? "{W}" : cost, power, toughness);
        foreach (var word in subject.Split(' '))
            if (Enum.TryParse<CardSubtype>(word, out var subtype) && SubtypeClasses.Creatures.Contains(subtype))
                definition.WithSubtype(subtype);
        if (subject.Contains("artifact creature", StringComparison.Ordinal)) definition.WithType(CardType.Artifact);
        return definition;
    }

    private static int Count(Permanent creature) => creature.Counters.Count(CounterType.PlusOnePlusOne);

    [Theory]
    [InlineData(EachStepEventGame.Upkeep, "source-counters", "put a +1/+1 counter on this creature")]
    [InlineData(EachStepEventGame.EachPlayersUpkeep, "controlled-creature-group-counters", "you may put two +1/+1 counters on this creature")]
    public async Task EachUpkeepCanPutCountersOnTheSource(string head, string row, string words)
    {
        const string step = "each-step";
        var product = new TriggerProductInAGameTests();
        product.ThePairIsInTheProductAndClaimed(step, head, row, words);
        await product.EachEventMakesTheInstructionHappenOnce(step, head, row, words);
    }
}
