using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DrawReplacementInAGameTests
{
    private const string Question = "Gain life instead of drawing?";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DrawStepAndEachSpellDrawAskBeforeShowingACard(int seats)
    {
        using var game = NewGame(seats);
        AddRule(game, game.Alice, "Life instead", GainLife(4), Question);
        var decisions = Watch(game);
        var drawn = game.Record<CardDrawnEvent>();
        var top = game.Alice.Zones.Library.CardsView.ToArray();

        game.Script(game.Alice).QueueYesNo(true);
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(24, game.Alice.LifeTotal);
        Assert.Empty(drawn);
        Assert.Equal(top, game.Alice.Zones.Library.CardsView);

        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(true);
        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(2)));

        Assert.Equal(28, game.Alice.LifeTotal);
        Assert.Same(top[0], Assert.Single(drawn).Card);
        Assert.Equal(1, drawn[0].Ordinal);
        Assert.Equal(1, game.Alice.CardsDrawnThisTurn);
        Assert.Equal(new[] { true, false, true }, Offers(decisions).Select(offer => Assert.IsType<bool>(offer.Answer)));
        Assert.All(Offers(decisions), offer => Assert.Same(game.Alice, offer.Decision.For));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AnEmptyLibraryStillOffersReplacementAndOnlyDecliningLoses(int seats, bool accept)
    {
        using var game = NewGame(seats, cards: 0);
        AddRule(game, game.Alice, "Life instead", GainLife(4), Question);
        var decisions = Watch(game);
        var drawn = game.Record<CardDrawnEvent>();

        game.Script(game.Alice).QueueYesNo(accept);
        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));

        Assert.Same(game.Alice, Assert.Single(Offers(decisions)).Decision.For);
        Assert.Equal(!accept, game.Alice.HasLost);
        Assert.Equal(accept ? 24 : 20, game.Alice.LifeTotal);
        Assert.Empty(drawn);
        Assert.Equal(0, game.Alice.CardsDrawnThisTurn);
    }

    [Theory]
    [InlineData(2, 0, true, 24)]
    [InlineData(2, 0, false, 26)]
    [InlineData(4, 1, true, 26)]
    [InlineData(4, 1, false, 24)]
    public async Task TheDrawerOrdersCompetingOffersAndCanDeclineEither(int seats, int first, bool acceptFirst, int life)
    {
        using var game = NewGame(seats);
        AddRule(game, game.Alice, "First rule", GainLife(4), Question);
        AddRule(game, game.Alice, "Second rule", GainLife(6), Question);
        game.SetTurn(game.Bob);
        var decisions = Watch(game);
        var drawn = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueReplacementOrder(first);
        game.Script(game.Alice).QueueYesNo(acceptFirst);
        if (!acceptFirst) game.Script(game.Alice).QueueYesNo(true);

        await CastDraw(game, game.Bob, TargetDraw(), game.Alice);

        Assert.Equal(life, game.Alice.LifeTotal);
        Assert.Empty(drawn);
        var order = Assert.Single(decisions.Entries, entry => entry.Decision.Context.Reason == DecisionReason.ReplacementOrder);
        Assert.Same(game.Alice, order.Decision.For);
        // Bob is active and his spell resolves: the drawer still answers from their own view (CR 121.6, 616.1).
        Assert.Same(game.Alice, order.Decision.Context.View!.Self);
        Assert.All(Offers(decisions), offer => Assert.Same(game.Alice, offer.Decision.Context.View!.Self));
        Assert.Equal(first == 0 ? "First rule" : "Second rule", Offers(decisions).First().Decision.Context.SourceName);
        Assert.Equal(acceptFirst ? 1 : 2, Offers(decisions).Count());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADrawProhibitionPrecedesTheReplacement(int seats)
    {
        using var game = NewGame(seats);
        game.Place(game.Bob, "Narset, Parter of Veils");
        var drawn = game.Record<CardDrawnEvent>();
        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));
        AddRule(game, game.Alice, "Life instead", GainLife(4), Question);
        var decisions = Watch(game);

        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(2)));

        Assert.Empty(Offers(decisions));
        Assert.Single(drawn);
        Assert.False(game.Services.Replacements.SavesFromEmptyLibrary(game.Alice));
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CompetingCopiesEachReplaceOnceAndChildrenRunInOrder(int seats)
    {
        using var game = NewGame(seats);
        var original = AddRule(game, game.Alice, "Double draw", new EffectDef.Draw(QuantityDef.Of(2)));
        Permanent copy;
        using (game.Game.EnterScope())
            copy = Assert.Single(TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones));
        var drawn = game.Record<CardDrawnEvent>();
        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));
        Assert.Equal(new[] { 1, 2, 3, 4 }, drawn.Select(draw => draw.Ordinal));

        copy.ChangeController(game.Bob);
        game.Leave(original, ZoneType.Exile);
        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));
        await CastDraw(game, game.Bob, new EffectDef.Draw(QuantityDef.Of(1)));

        Assert.Equal(5, drawn.Count(draw => draw.Player == game.Alice));
        Assert.Equal(2, drawn.Count(draw => draw.Player == game.Bob));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CountReplacementFinishesFirstAndCannotReapplyToChildDraws(int seats)
    {
        using var game = NewGame(seats);
        game.Place(game.Alice, "Quantum Riddler");
        AddRule(game, game.Alice, "Double draw", new EffectDef.Draw(QuantityDef.Of(2)));
        var drawn = game.Record<CardDrawnEvent>();

        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));

        Assert.Equal(4, drawn.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AllOfTheActiveSeatsDrawsFinishBeforeTheNextSeatStarts(int seats)
    {
        using var game = NewGame(seats);
        AddRule(game, game.Alice, "Every draw", GainLife(4), Question, TriggerPlayer.APlayer);
        game.SetTurn(game.Bob);
        var decisions = Watch(game);
        foreach (var player in game.Players)
        {
            game.Script(player).QueueYesNo(false);
            game.Script(player).QueueYesNo(false);
        }

        await CastDraw(game, game.Alice, new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), QuantityDef.Of(2)));

        var apnap = game.Players.Skip(1).Append(game.Alice);
        Assert.Equal(apnap.SelectMany(player => new[] { player, player }), Offers(decisions).Select(offer => offer.Decision.For));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsPreferAnActualCardToLifeUnlessTheLibraryIsEmpty(bool searchBot, bool empty)
    {
        using var game = NewGame(2, cards: empty ? 0 : 1);
        AddRule(game, game.Alice, "Life instead", GainLife(1), Question);
        var decisions = Watch(game);
        var spell = PutDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));
        Assert.True(await game.CastAsync(game.Alice, spell));
        game.SetAgent(game.Alice, searchBot ? Majik.Bot.BotSeat.Create(game.Alice, "Draw fixture", seed: 7)
            : new HeuristicBotAgent());

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(empty, Assert.Single(Offers(decisions)).Answer);
        Assert.False(game.Alice.HasLost);
        Assert.Equal(empty ? 21 : 20, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSubstituteFinishesItsOwnChoiceBeforeRevealingAndTheNextDrawStartsFresh(int seats)
    {
        var deck = new TestSeat(Deck: ["Forest", "Grizzly Bears", "Island"]);
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
        AddRule(game, game.Alice, "Reveal instead",
            new EffectDef.RevealToMatch(RevealMatch.ChosenKind, RevealHitDestination.Hand, RevealRemainderDestination.RandomBottom),
            Question);
        var log = Watch(game);
        var reveals = game.Record<CardRevealedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueMode(1);

        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(2)));

        Assert.Equal(new[] { DecisionReason.May, DecisionReason.Modes, DecisionReason.May, DecisionReason.Modes },
            log.Entries.Where(e => e.Decision.Context.Reason is DecisionReason.May or DecisionReason.Modes)
                .Select(e => e.Decision.Context.Reason));
        Assert.Equal(new[] { "Forest", "Grizzly Bears" }, reveals.Select(e => e.Card.Name));
        Assert.Equal(new[] { "Forest", "Grizzly Bears" }, game.Alice.Zones.Hand.CardsView.Select(card => card.Name));
        Assert.Empty(drawn);
        Assert.Equal(0, game.Alice.CardsDrawnThisTurn);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSubstituteNamesTheDrawerAsThatPlayerAndTheControllerAsYou(int seats)
    {
        using var game = NewGame(seats);
        AddRule(game, game.Alice, "Theirs", new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.DealDamage(new Affected.TriggeringPlayer(), QuantityDef.Of(2)), GainLife(4))),
            Question, TriggerPlayer.AnOpponent);
        var decisions = Watch(game);
        game.Script(game.Bob).QueueYesNo(true);
        var caster = seats == 4 ? game.Carol : game.Alice;

        await CastDraw(game, caster, TargetDraw(), game.Bob);

        Assert.Same(game.Bob, Assert.Single(Offers(decisions)).Decision.For);
        Assert.Equal(24, game.Alice.LifeTotal);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(0, game.Bob.CardsDrawnThisTurn);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheMiddleOfThreeDrawsBecomesTwoThatAnotherReplacementStillSees(int seats)
    {
        using var game = NewGame(seats);
        AddRule(game, game.Alice, "Two cards", new EffectDef.Draw(QuantityDef.Of(2)), Question);
        AddRule(game, game.Alice, "Life", GainLife(4), Question);
        var decisions = Watch(game);
        var drawn = game.Record<CardDrawnEvent>();
        var script = game.Script(game.Alice);
        // The first draw: neither. The second: two cards, one of them life. The third: life.
        foreach (var order in new[] { 0, 0, 1 }) script.QueueReplacementOrder(order);
        foreach (var answer in new[] { false, false, true, true, false, true }) script.QueueYesNo(answer);

        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(3)));

        Assert.Equal(new[] { "Two cards", "Life", "Two cards", "Life", "Life", "Life" },
            Offers(decisions).Select(offer => offer.Decision.Context.SourceName));
        Assert.Equal(new[] { 1, 2 }, drawn.Select(draw => draw.Ordinal));
        Assert.Equal(28, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ASourceLostBetweenTwoDrawsOffersNothingForTheRest(int seats, bool stolen)
    {
        using var game = NewGame(seats);
        var rule = AddRule(game, game.Alice, "Life", GainLife(4), Question);
        var decisions = Watch(game);
        var drawn = game.Record<CardDrawnEvent>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(draw =>
        {
            if (draw.Ordinal != 1) return;
            if (stolen) rule.ChangeController(game.Bob);
            else game.Leave(rule, ZoneType.Exile);
        });
        game.Script(game.Alice).QueueYesNo(false);

        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(3)));

        Assert.Single(Offers(decisions));
        Assert.Equal(3, drawn.Count);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task DredgeCompetesWithTheOfferForTheSameDraw(int seats, bool dredges)
    {
        using var game = NewGame(seats);
        var dredger = Assert.IsAssignableFrom<Card>(game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard));
        Majik.Core.Keywords.DredgeFactory.Build(dredger, 6, game.Services.Replacements);
        AddRule(game, game.Alice, "Life", GainLife(4), Question);
        var drawn = game.Record<CardDrawnEvent>();
        // Decline the first of the two and take the other (CR 616.1, 702.52a).
        game.Script(game.Alice).QueueReplacementOrder(dredges ? 1 : 0);
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(true);

        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));

        Assert.Empty(drawn);
        Assert.Equal(dredges ? ZoneType.Hand : ZoneType.Graveyard, dredger.Zone);
        Assert.Equal(dredges ? 20 : 24, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task OneHundredEligibleSourcesOfferOneOrderChoice()
    {
        using var game = NewGame(2);
        for (var i = 0; i < 100; i++)
            AddRule(game, game.Alice, $"Rule {i}", GainLife(i + 1), Question);
        var decisions = Watch(game);
        game.Script(game.Alice).QueueReplacementOrder(99);
        game.Script(game.Alice).QueueYesNo(true);

        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));

        var order = Assert.IsType<ChooseOption>(Assert.Single(decisions.Entries,
            entry => entry.Decision.Context.Reason == DecisionReason.ReplacementOrder).Decision);
        Assert.Equal(100, order.Options.Count);
        Assert.Equal("Rule 99", Assert.Single(Offers(decisions)).Decision.Context.SourceName);
        Assert.Equal(120, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task ReplacingTheFirstAttemptKeepsMiracleForTheFirstActualDraw()
    {
        var deck = new TestSeat(Deck: ["Terminus", "Forest", "Island"]);
        using var game = new TestGame(deck, deck);
        AddRule(game, game.Alice, "Life instead", GainLife(4), Question);
        var top = Assert.IsAssignableFrom<Card>(game.Alice.Zones.Library.CardsView[0]);
        var drawn = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueYesNo(true);

        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));

        Assert.Null(top.RuntimeMiracleCost);
        Assert.Empty(drawn);
        Assert.Same(top, game.Alice.Zones.Library.CardsView[0]);
        game.Script(game.Alice).QueueYesNo(false);
        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));

        Assert.NotNull(top.RuntimeMiracleCost);
        Assert.Equal(1, Assert.Single(drawn).Ordinal);
    }

    [Fact]
    public async Task ASearchSandboxCanReplaceADrawWithoutChangingTheLiveGame()
    {
        using var live = NewGame(4);
        AddRule(live, live.Alice, "Life instead", GainLife(4), Question);
        Assert.True(await live.CastAsync(live.Alice, PutDraw(live, live.Alice, new EffectDef.Draw(QuantityDef.Of(1)))));
        var pending = StateFingerprint.Of(live.Players, live.Services.Stack, live.Services.Triggers.PendingCount);
        var fork = SandboxGame.From(live.Players, new GameRandom(7), player =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            if (player.Name == live.Alice.Name) agent.QueueYesNo(true);
            return agent;
        }, live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        var drawer = fork.State.PlayerFor(live.Alice);
        Assert.Equal(24, drawer.LifeTotal);
        Assert.Equal(0, drawer.CardsDrawnThisTurn);
        Assert.Equal(pending, StateFingerprint.Of(live.Players, live.Services.Stack, live.Services.Triggers.PendingCount));
        live.Script(live.Alice).QueueYesNo(false);
        await live.ResolveAsync();
        Assert.Equal(20, live.Alice.LifeTotal);
        Assert.Equal(1, live.Alice.CardsDrawnThisTurn);
    }

    [Fact]
    public async Task TransformingTurnsTheFrontFaceDrawReplacementOffAndOn()
    {
        using var game = NewGame(2);
        var front = CardDefinition.Creature("Draw Fixture Front", "{1}", 1, 1)
            .WithAbility(new DrawReplacementDef(TriggerPlayer.You, GainLife(4), Question)).Build().Faces[0];
        var back = CardDefinition.Creature("Draw Fixture Back", "", 2, 2).Build().Faces[0];
        var definition = new CardDefinition("Draw Fixture Front // Draw Fixture Back", Layout.Transform, Seq.Of(front, back));
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice)));
        var reference = source.Ref;
        var draw = new EffectDef.Draw(QuantityDef.Of(1));
        var offers = Watch(game);
        var drawn = game.Record<CardDrawnEvent>();

        Assert.True(game.Services.Replacements.SavesFromEmptyLibrary(game.Alice));
        game.Script(game.Alice).QueueYesNo(true);
        await CastDraw(game, game.Alice, draw);
        Assert.Empty(drawn);

        Turn();
        Assert.True(source.MdfcState!.IsBackFace);
        Assert.False(game.Services.Replacements.SavesFromEmptyLibrary(game.Alice));
        await CastDraw(game, game.Alice, draw);
        Assert.Single(drawn);
        Assert.Single(Offers(offers));

        Turn();
        Assert.False(source.MdfcState.IsBackFace);
        Assert.Equal(reference, source.Ref);
        Assert.True(game.Services.Replacements.SavesFromEmptyLibrary(game.Alice));
        game.Script(game.Alice).QueueYesNo(true);
        await CastDraw(game, game.Alice, draw);
        Assert.Single(drawn);
        Assert.Equal(2, Offers(offers).Count());
        Assert.Equal(28, game.Alice.LifeTotal);

        void Turn()
        {
            using var scope = game.Game.EnterScope();
            Assert.True(Transforming.Transform(ResolutionContext.For(game.Alice, null, game.Context(), null), source));
        }
    }

    private static EffectDef GainLife(int amount) => new EffectDef.GainLife(QuantityDef.Of(amount));

    private static EffectDef TargetDraw() => new EffectDef.PlayersDraw(new Drawers.Target(0), QuantityDef.Of(1));

    private static Permanent AddRule(TestGame game, Player owner, string name, EffectDef effect, string? question = null,
        TriggerPlayer whose = TriggerPlayer.You) =>
        Assert.IsAssignableFrom<Permanent>(game.Place(owner, ReplacementCard(owner, name, effect, question, whose)));

    private static ICard ReplacementCard(Player owner, string name, EffectDef effect, string? question,
        TriggerPlayer whose = TriggerPlayer.You) =>
        DefinitionBuild.Build(CardDefinition.Enchantment(name, "{0}").WithAbility(new DrawReplacementDef(whose, effect, question)).Build(), owner);

    private static CardDefinition DrawSpell(EffectDef effect, bool targeted = false) =>
        CardDefinition.Instant("Draw fixture", "{0}").WithSpell(new SpellDef(
            targeted ? Seq.Of(Majik.Core.Targeting.TargetSpec.Player()) : default, effect)).Build();

    private static ICard PutDraw(TestGame game, Player caster, EffectDef effect, bool targeted = false) =>
        game.Place(caster, DefinitionBuild.Build(DrawSpell(effect, targeted), caster), ZoneType.Hand);

    private static async Task CastDraw(TestGame game, Player caster, EffectDef effect, params object[] targets)
    {
        Assert.True(await game.CastAsync(caster, PutDraw(game, caster, effect, targets.Length != 0), targets));
        await game.ResolveAsync();
    }

    private static DecisionLog Watch(TestGame game)
    {
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        return decisions;
    }

    private static IEnumerable<DecisionLogEntry> Offers(DecisionLog decisions) =>
        decisions.Entries.Where(entry => entry.Decision is YesNo && entry.Decision.Context.Prompt == Question);
}
