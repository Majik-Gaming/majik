using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OpponentExileCastInAGameTests
{
    [Theory]
    [InlineData(2, "Bonecrusher Giant", 2)]
    [InlineData(4, "Wear // Tear", 1)]
    [InlineData(2, "Blaze", 1)]
    [InlineData(4, "Bala Ged Recovery // Bala Ged Sanctuary", 3)]
    [SecondEffectCase]
    public async Task AProposedSpellFaceDeterminesEligibilityAndXIsZero(int seats, string name, int manaValue)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(game.Alice, Uhura);
        var hit = PutOnTop(game, foe, name);
        var anthem = game.Place(foe, "Glorious Anthem");
        game.Place(game.Alice, "Forest");
        game.SetTurn(foe, StepStateType.End);
        var casts = game.Record<SpellCastEvent>();
        var target = name switch
        {
            "Wear // Tear" => (object)anthem,
            "Bala Ged Recovery // Bala Ged Sanctuary" => game.Place(game.Alice, "Forest", ZoneType.Graveyard),
            _ => foe,
        };
        game.Script(game.Alice).QueueChoice(options =>
        {
            game.Script(game.Alice).QueueTargets([target]);
            return [Assert.Single(options)];
        });

        Assert.True(await Activate(game, source, foe));
        await game.ResolveAsync();

        var cast = Assert.Single(casts);
        Assert.Equal(manaValue, cast.AnnouncedManaValue);
        Assert.Same(game.Alice, cast.Spell.Controller);
        Assert.Equal(hit.Owner, cast.Spell.Card!.Owner);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 1)]
    [InlineData(4, 2)]
    [SecondEffectCase]
    public async Task AFreeCastStillRequiresTheCardsDiscardCost(int seats, int discardable)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(game.Alice, Uhura);
        var reunion = PutOnTop(game, foe, "Cathartic Reunion");
        game.Place(game.Alice, "Forest");
        var payment = Enumerable.Range(0, discardable).Select(_ => game.Place(game.Alice, "Forest", ZoneType.Hand)).ToArray();
        var choices = new DecisionLog();
        choices.Attach(game.Game);
        var casts = game.Record<SpellCastEvent>();
        if (discardable == 2)
        {
            game.Script(game.Alice).QueueChoice(_ => [reunion]);
            game.Script(game.Alice).QueueChoice(_ => payment);
        }

        Assert.True(await Activate(game, source, foe));
        await game.ResolveAsync();

        if (discardable == 2)
        {
            Assert.Same(reunion, Assert.Single(casts).Spell.Card);
            Assert.All(payment, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        }
        else
        {
            Assert.Empty(casts);
            Assert.DoesNotContain(choices.Entries, entry => entry.Decision.Context.Reason == DecisionReason.CastOffer);
            Assert.Same(reunion, foe.Zones.Library.CardsView[^1]);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [SecondEffectCase]
    public async Task ReplacedMovesAndLaterIncarnationsDoNotRejoinTheBatch(int seats, bool returned)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(game.Alice, Uhura);
        var opt = PutOnTop(game, foe, "Opt");
        var redirected = PutOnTop(game, foe, "Divination");
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Island");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == redirected && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Graveyard }, oneShot: true));
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueChoice(options =>
        {
            Assert.Same(opt, Assert.Single(options));
            Assert.All(game.Players, viewer => Assert.True(SeatCardView.Of(viewer, opt).MayKnowFace));
            if (!returned) return [];
            var reference = opt.Ref;
            game.Services.Zones.MoveCard(opt, ZoneType.Exile, ZoneType.Graveyard);
            game.Services.Zones.MoveCard(opt, ZoneType.Graveyard, ZoneType.Exile);
            Assert.NotEqual(reference, opt.Ref);
            return [opt];
        });

        Assert.True(await Activate(game, source, foe));
        await game.ResolveAsync();

        Assert.Empty(casts);
        Assert.Equal(ZoneType.Graveyard, redirected.Zone);
        Assert.Equal(returned ? ZoneType.Exile : ZoneType.Library, opt.Zone);
        if (!returned) Assert.Same(opt, foe.Zones.Library.CardsView[^1]);
    }

    [Theory]
    [InlineData(2, 0, 1)]
    [InlineData(4, 1, 0)]
    [InlineData(4, 2, 1)]
    public async Task EmptyAndShortLibrariesUseOnlyCardsPresent(int seats, int lands, int cards)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(game.Alice, Uhura);
        foreach (var card in foe.Zones.Library.CardsView.ToArray())
            game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Graveyard);
        if (cards > 0) PutOnTop(game, foe, "Forest");
        foreach (var name in new[] { "Forest", "Island" }.Take(lands)) game.Place(game.Alice, name);
        var moves = game.Record<CardMovedEvent>();
        var choices = new DecisionLog();
        choices.Attach(game.Game);

        Assert.True(await Activate(game, source, foe));
        await game.ResolveAsync();

        Assert.Equal(Math.Min(lands, cards), moves.Count(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile));
        Assert.Equal(cards, foe.Zones.Library.Count);
        Assert.DoesNotContain(choices.Entries, entry => entry.Decision.Context.Reason == DecisionReason.CastOffer);
    }

    [Fact]
    public async Task ACopyRetargetsAnotherLibraryAfterTheSourceChangesControlAndLeaves()
    {
        using var game = Table(4);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Uhura);
        var first = PutOnTop(game, game.Bob, "Opt");
        var second = PutOnTop(game, game.Carol, "Divination");
        game.Place(you, "Forest");
        Assert.True(await Activate(game, source, game.Bob));
        var original = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        game.Script(you).QueueTargets([game.Carol]);
        using (game.Game.EnterScope())
            await OntoTheStack.CopyActivationAsync(game.Services.Stack, original, you, game.Services.EventBus,
                game.Context(you), AgentDecisions.Of(game.Script(you)));
        source.ChangeController(game.Bob);
        game.Leave(source, ZoneType.Graveyard);
        game.Script(you).QueueChoice(options => { Assert.Same(second, Assert.Single(options)); return [second]; });
        game.Script(you).QueueChoice(options => { Assert.Same(first, Assert.Single(options)); return [first]; });
        var casts = game.Record<SpellCastEvent>();

        await game.ResolveAsync();
        await game.ResolveAsync();
        await game.ResolveAsync();

        Assert.Equal(new ICard[] { second, first }, casts.Select(cast => cast.Spell.Card));
        Assert.All(casts, cast => Assert.Same(you, cast.Spell.Controller));
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, true)]
    public async Task BothBotsUseTheActivationWindowAndCastFromPublicCards(int seats, bool shipped, bool ownTurn)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(you, Uhura);
        foreach (var other in game.Players.Skip(1))
        {
            PutOnTop(game, other, "Grizzly Bears");
            PutOnTop(game, other, "Divination");
        }
        game.SetTurn(ownTurn ? you : foe, ownTurn ? StepStateType.PostCombatMain : StepStateType.End);
        game.AddMana(you, "4");
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Default", 618, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        game.Place(you, "Forest");
        game.Place(you, "Island");
        var casts = game.Record<SpellCastEvent>();

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(Assert.Single(source.Abilities.OfType<ActivatedAbility>()), action.Ability);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal("Divination", Assert.Single(casts).Spell.Card!.Name);
    }

    // CR 601.3e, 712.8b. The face proposed as the spell decides, not the front of the exiled card.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task AModalBackFaceIsOfferedOnlyWhenThatSpellIsAnInstantOrSorcery(int seats, bool spellOnTheBack)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(game.Alice, Uhura);
        game.Place(game.Alice, "Forest");
        var front = CardDefinition.Creature("Fixture Reader", "{1}", 2, 2).Build();
        var back = spellOnTheBack
            ? CardDefinition.Sorcery("Fixture Lesson", "{5}").Spell(_ => { }, new EffectDef.GainLife(QuantityDef.Of(3))).Build()
            : CardDefinition.Creature("Fixture Giant", "{5}", 5, 5).Build();
        var hit = PutOnTop(game, foe, ResolvingCastFromSetTests.Modal(game, front, back, foe));
        var casts = game.Record<SpellCastEvent>();
        var life = game.Alice.LifeTotal;
        if (spellOnTheBack) game.Script(game.Alice).QueueChoice(options => [Assert.Single(options)]);

        Assert.True(await Activate(game, source, foe));
        await game.ResolveAsync();
        await game.ResolveAsync();

        if (spellOnTheBack)
        {
            Assert.Equal(5, Assert.Single(casts).AnnouncedManaValue);
            Assert.Equal(life + 3, game.Alice.LifeTotal);
            Assert.Same(hit, Assert.Single(foe.Zones.Graveyard.CardsView));
        }
        else
        {
            Assert.Empty(casts);
            Assert.Same(hit, foe.Zones.Library.CardsView[^1]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotNamesAnOpponentWhoHasCardsToExile(bool shipped)
    {
        using var game = Table(4);
        var you = game.Alice;
        game.Place(you, Uhura);
        game.Place(you, "Forest");
        for (var i = 0; i < 4; i++) game.Place(game.Bob, "Hill Giant");
        foreach (var card in game.Bob.Zones.Library.CardsView.ToArray())
            game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Graveyard);
        game.SetTurn(game.Bob, StepStateType.End);
        game.AddMana(you, "4");
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Default", 618, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var exiled = game.Record<CardMovedEvent>();

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Single(exiled, move => move is { FromZone: ZoneType.Library, ToZone: ZoneType.Exile });
    }

    [Theory]
    [InlineData("Target opponent", "Target player")]
    [InlineData("differently named lands", "lands")]
    [InlineData("instant or sorcery", "nonland")]
    [InlineData("random order", "order of their choice")]
    public void OnlyTheProvedWordingRoundTrips(string oldWords, string newWords)
    {
        var family = new ActivatedOpponentExileCastFamily();
        var card = EmbeddedCardRepository.Shared.GetByName(Uhura)!;
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number == 1).Text;
        var reading = family.Read(card, line);
        Assert.NotNull(reading);
        Assert.Equal(line, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
        Assert.Null(family.Read(card, line.Replace(oldWords, newWords, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task OptionalKickerCanBePaidByTheCaster(int seats, bool kick)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(game.Alice, Uhura);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var vines = PutOnTop(game, foe, "Vines of Vastwood");
        game.Place(game.Alice, "Forest");
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueChoice(_ =>
        {
            game.Script(game.Alice).QueueTargets([bear]);
            return [vines];
        });
        game.Script(game.Alice).QueueMode(kick ? 1 : 0);

        Assert.True(await Activate(game, source, foe));
        await game.ResolveAsync();

        Assert.Equal(kick ? 6 : 2, bear.GetEffectivePower());
        Assert.Equal(kick ? 0 : 1, game.Alice.ManaPool.Total);
        Assert.Same(vines, Assert.Single(foe.Zones.Graveyard.CardsView));
    }

    [Fact]
    public async Task OneHundredObjectsMoveAsOneBatchWithoutRevealingTheRandomOrder()
    {
        using var game = Table(4);
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(game.Alice, Uhura);
        foreach (var name in EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue)
                     .Where(card => card.TypeLine == "Basic Land — Forest" || card.TypeLine == "Land")
                     .Select(card => card.Name).Order(StringComparer.Ordinal).Take(100))
            game.Place(game.Alice, name);
        var cards = Enumerable.Range(0, 100).Select(_ => PutOnTop(game, foe, "Forest")).Reverse().ToArray();
        var movement = game.Record<CardMovedEvent>();

        Assert.True(await Activate(game, source, foe));
        await game.ResolveAsync();

        var exile = movement.Where(move => move is { FromZone: ZoneType.Library, ToZone: ZoneType.Exile }).ToArray();
        var returned = movement.Where(move => move is { FromZone: ZoneType.Exile, ToZone: ZoneType.Library }).ToArray();
        Assert.Equal(cards, exile.Select(move => move.Card));
        Assert.Equal(cards, returned.Select(move => move.Card));
        Assert.NotNull(exile[0].Simultaneous);
        Assert.All(exile, move => Assert.Equal(exile[0].Simultaneous, move.Simultaneous));
        var bottom = foe.Zones.Library.CardsView.TakeLast(100).ToArray();
        Assert.True(cards.ToHashSet<ICard>().SetEquals(bottom));
        Assert.False(cards.SequenceEqual(bottom));
    }
    private static Task<bool> Activate(TestGame game, Permanent source, Player opponent)
    {
        game.AddMana(game.Alice, "4");
        return game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), opponent);
    }
}
