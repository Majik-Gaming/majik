using Majik.Bot;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class DrawThenHandEntryInAGameTests
{
    private const string Arex = "Lt. Arex, Ever-Adapting";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Arex, 1)]
    [Validates(Arex, 2)]
    [Validates(Arex, 3)]
    public async Task ArexDrawsBeforeOfferingTheLands(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Island");
        game.Place(you, "Island");
        game.Place(game.Bob, "Swamp");
        var held = game.Place(you, "Wastes", ZoneType.Hand);
        var nonland = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var arex = (Permanent)game.Place(you, Arex, ZoneType.Hand);
        var drawn = you.Zones.Library.GetCards().Take(3).ToArray();
        var draws = game.Record<CardDrawnEvent>();
        Size(arex, 1);
        Assert.Equal(7, SpellManaValue.Of(arex));
        Assert.True(arex.IsEffectivelyCreature());
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(you).QueueChoice(options =>
        {
            Assert.Equal(drawn, draws.Select(draw => draw.Card));
            Assert.Equal(4, options.Count);
            Assert.Contains(held, options);
            Assert.DoesNotContain(nonland, options);
            foreach (var card in drawn) Assert.Contains(card, options);
            return drawn;
        });

        game.AddMana(you, "5GU");
        Assert.True(await game.CastAsync(you, arex));
        Assert.Equal(ZoneType.Stack, arex.Zone);
        Size(arex, 1);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, arex.Zone);
        Assert.True(arex.HasEffectiveKeyword("Trample"));
        Size(arex, 4);
        Assert.All(drawn.Cast<Permanent>(), card =>
        {
            Assert.Equal(ZoneType.Battlefield, card.Zone);
            Assert.True(card.IsTapped);
        });
        Assert.Equal(ZoneType.Hand, held.Zone);
        Assert.Equal(0, game.Services.LandDrops.DropsUsedThisTurn(you));
        var choice = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseSome<ICard>>());
        Assert.False(choice.Check([drawn[0], drawn[0]]).IsLegal);
        Assert.False(choice.Check([.. drawn, held]).IsLegal);
        Assert.True(choice.Check([]).IsLegal);

        arex.ClearSummoningSickness();
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(arex, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, arex)]));
        await game.RunTurnAsync(you);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSizeTracksCurrentLandNamesInEveryOrdinaryZone(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var forest = game.Place(you, "Forest");
        var spare = game.Place(you, "Forest");
        var exileLand = game.Place(you, "Swamp", ZoneType.Exile);
        ZoneType[] zones = [ZoneType.Hand, ZoneType.Library, ZoneType.Graveyard, ZoneType.Exile, ZoneType.Command, ZoneType.Battlefield];
        var copies = zones.Select(zone => (Permanent)game.Place(you, Arex, zone)).ToArray();
        game.Place(game.Bob, "Island");

        Assert.All(copies, card => Size(card, 1));
        game.MoveOntoBattlefield(you, exileLand);
        Assert.All(copies, card => Size(card, 2));
        game.Leave(forest, ZoneType.Graveyard);
        Assert.All(copies, card => Size(card, 2));
        game.Leave(spare, ZoneType.Exile);
        Assert.All(copies, card => Size(card, 1));
        exileLand.ChangeController(game.Bob);
        Assert.All(copies, card => Size(card, 0));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplacedDrawAndEntryDoNotChangeTheRestOfTheInstruction(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.SetTurn(game.Bob);
        game.Place(you, "Island");
        var held = game.Place(you, "Wastes", ZoneType.Hand);
        var extra = game.Place(you, "Swamp", ZoneType.Hand);
        var drawn = you.Zones.Library.GetCards().Take(2).ToArray();
        var draws = game.Record<CardDrawnEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (draw, _) => draw.Player == you, (_, _) => null, oneShot: true));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == held && move.ToZone == ZoneType.Battlefield, (_, _) => null));

        game.Script(you).QueueChoice(options =>
        {
            Assert.Equal(drawn, draws.Select(draw => draw.Card));
            Assert.Equal(4, options.Count);
            return [held, .. drawn];
        });
        var arex = game.Enter(you, Arex);
        game.Leave(arex, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, held.Zone);
        Assert.Equal(ZoneType.Hand, extra.Zone);
        Assert.All(drawn, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
        Assert.Equal(0, game.Services.LandDrops.DropsUsedThisTurn(you));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AShortLibraryOrNoLandDoesNotSkipTheOtherInstruction(int seats, bool hasLand)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.Place(you, "Island");
        var choiceCount = 0;
        game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is ChooseSome<ICard> { Context.Reason: DecisionReason.FromHand }) choiceCount++;
        };
        var keep = you.Zones.Library.GetCards().Last();
        foreach (var card in you.Zones.Library.GetCards().Where(card => card != keep).ToArray())
            game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Graveyard, you);
        var land = hasLand ? game.Place(you, "Forest", ZoneType.Hand) : null;
        if (land is not null) game.Script(you).QueueChoice(_ => [land]);
        var drawn = game.Record<CardDrawnEvent>();
        var moved = game.Record<CardMovedEvent>();
        game.Enter(you, Arex);
        await game.ResolveAsync();

        Assert.Same(keep, Assert.Single(drawn).Card);
        Assert.Equal(hasLand ? 1 : 0, choiceCount);
        if (land is not null)
            Assert.Contains(moved, move => move.Card == land && move.ToZone == ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachLandInTheBatchSeesItselfAndTheOtherEntrants(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.Place(you, "Island");
        var landfall = new TriggeredAbilityDef(
            new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Land)),
            new EffectDef.GainLife(QuantityDef.Of(1)));
        Permanent Land(string name, ZoneType zone) =>
            (Permanent)game.Place(you, DefinitionBuild.Build(CardDefinition.Land(name).WithAbility(landfall).Build(), you), zone);
        Land("Landfall observer", ZoneType.Battlefield);
        var batch = new[] { Land("First entrant", ZoneType.Hand), Land("Second entrant", ZoneType.Hand), Land("Third entrant", ZoneType.Hand) };
        game.Script(you).QueueChoice(_ => batch);
        game.Enter(you, Arex);
        var before = you.LifeTotal;

        await game.ResolveAsync();

        Assert.Equal(before + 12, you.LifeTotal);
        Assert.All(batch, land => Assert.True(land.IsTapped));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsPutTheDrawnLandsFromTheirOwnHand(int seats, bool desktopBot)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.Place(you, "Island");
        var opposingLand = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var drawn = you.Zones.Library.GetCards().Take(3).Cast<Permanent>().ToArray();
        game.SetAgent(you, desktopBot ? new BotPlayerAgent(you, new BotConfig("Default")) : new HeuristicBotAgent());
        game.Enter(you, Arex);

        await game.ResolveAsync();

        Assert.All(drawn, land =>
        {
            Assert.Equal(ZoneType.Battlefield, land.Zone);
            Assert.True(land.IsTapped);
        });
        Assert.Equal(ZoneType.Hand, opposingLand.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AHandOfOneHundredLandsStillOffersJustOneChoiceWithThePrintedCap(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.Place(you, "Island");
        var lands = Enumerable.Range(0, 100).Select(_ => game.Place(you, "Forest", ZoneType.Hand)).ToArray();
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(you).QueueChoice(_ => lands[^3..]);
        game.Enter(you, Arex);

        await game.ResolveAsync();

        var choice = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseSome<ICard>>());
        Assert.Equal(103, choice.Options.Count);
        Assert.Equal(3, choice.AtMost);
        Assert.Equal(3, lands.Count(land => land.Zone == ZoneType.Battlefield));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OriginalAndCopyUseTheirOwnControllersAfterArexChangesHandsAndLeaves(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var copyController = game.Bob;
        game.Place(you, "Island");
        game.Place(copyController, "Island");
        var yours = game.Place(you, "Wastes", ZoneType.Hand);
        var theirs = game.Place(copyController, "Swamp", ZoneType.Hand);
        var arex = (Permanent)game.Enter(you, Arex);
        await CounterAbilityGame.PutPending(game, you);
        var original = Assert.IsType<StackEntry>(Assert.Single(game.Services.Stack.TargetableOnStack()));
        OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, copyController, game.Services.EventBus);
        arex.ChangeController(copyController);
        game.Leave(arex, ZoneType.Exile);
        game.Script(you).QueueChoice(_ => [yours]);
        game.Script(copyController).QueueChoice(_ => [theirs]);
        var draws = game.Record<CardDrawnEvent>();

        await game.ResolveAsync();

        Assert.Equal(new[] { copyController, copyController, copyController, you, you, you },
            draws.Select(draw => draw.Player));
        Assert.Same(you, ((Permanent)yours).Controller);
        Assert.Same(copyController, ((Permanent)theirs).Controller);
        Assert.Equal(ZoneType.Battlefield, yours.Zone);
        Assert.Equal(ZoneType.Battlefield, theirs.Zone);
    }

    [Theory]
    [InlineData(2, "Draw two cards, then you may put up to one basic land card from your hand onto the battlefield tapped.", 1)]
    [InlineData(4, "Draw two cards. Then you may put up to two basic land cards from your hand onto the battlefield tapped.", 2)]
    public async Task TheSameTypedPairReadsASpellWithDifferentCountsAndFilter(int seats, string printed, int limit)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var family = new OrderedStepsSpellFamily();
        var row = new CardEntity { Name = "Entry spell fixture", TypeLine = "Instant", ManaCost = "{U}", OracleText = printed };
        var reading = family.Read(row, printed);
        Assert.NotNull(reading);
        Assert.Equal(printed, family.TryRender(reading));
        var spell = family.DefineSpell(reading);
        Assert.NotNull(spell);
        var definition = CardDefinition.Instant(row.Name, row.ManaCost)
            .Spell(static _ => { }, spell.Effect).Build();
        var card = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
        var nonbasic = game.Place(you, "Command Tower", ZoneType.Hand);
        var drawn = you.Zones.Library.GetCards().Take(2).ToArray();
        game.Script(you).QueueChoice(options =>
        {
            Assert.Equal(drawn, options.Cast<ICard>());
            return drawn.Take(limit).ToArray();
        });

        game.AddMana(you, "U");
        Assert.True(await game.CastAsync(you, card));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, nonbasic.Zone);
        Assert.All(drawn.Take(limit).Cast<Permanent>(), land =>
        {
            Assert.True(land.IsTapped);
            Assert.Equal(ZoneType.Battlefield, land.Zone);
        });
        Assert.All(drawn.Skip(limit), land => Assert.Equal(ZoneType.Hand, land.Zone));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACardThatLeftAndReturnedIsNoLongerTheOfferedObject(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.Place(you, "Island");
        var land = game.Place(you, "Forest", ZoneType.Hand);
        var named = land.Ref;
        game.Script(you).QueueChoice(_ =>
        {
            game.Services.Zones.MoveCard(land, ZoneType.Hand, ZoneType.Graveyard, you);
            game.Services.Zones.MoveCard(land, ZoneType.Graveyard, ZoneType.Hand, you);
            return [land];
        });
        game.Enter(you, Arex);
        await game.ResolveAsync();

        Assert.NotEqual(named, land.Ref);
        Assert.Equal(ZoneType.Hand, land.Zone);
    }

    private static void Size(Permanent arex, int size)
    {
        if (arex.Zone == ZoneType.Battlefield)
            Assert.Equal((size, size), (arex.GetEffectivePower(), arex.GetEffectiveToughness()));
        else
            Assert.Equal((size, size), arex.CardPowerAndToughness());
    }

    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: ["Plains", "Forest", "Mountain", .. Enumerable.Repeat("Grizzly Bears", 9)]);
        return new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
    }
}
