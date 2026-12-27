using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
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

[Trait("Category", "Guard")]
[PlaysFamily(ActivatedDrawThenHandEntryFamily.FamilyName)]
public sealed partial class ActivatedDrawThenHandEntryInAGameTests
{
    private const string Tube = "Jefferies Tube";
    private const string Gretchen = "Gretchen Titchwillow";
    private const string Single = "You may put a land card from your hand onto the battlefield tapped, or choose none";
    private const string Draw = "{4}, {T}: Draw a card. You may put a land card from your hand onto the battlefield tapped.";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayDrawLine(name, 2));

    [Theory]
    [InlineData(2, Tube)]
    [InlineData(4, Tube)]
    [InlineData(2, Gretchen)]
    [InlineData(4, Gretchen)]
    public Task TheDrawnLandCanEnterAfterTheLandPlay(int seats, string name) => PlayDrawLine(name, seats);

    private static async Task PlayDrawLine(string name, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.SetTurn(you);
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var source = (Permanent)await ScenarioKit.Cast(game, you, name, card.ManaCost!);
        await game.ResolveAsync();
        var played = game.Place(you, "Island", ZoneType.Hand);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(played)));
        var land = Assert.IsAssignableFrom<Permanent>(you.Zones.Library.GetCards().First());
        var draws = game.Record<CardDrawnEvent>();
        game.Script(you).QueueFromHand(options =>
        {
            Assert.Same(land, Assert.Single(options));
            Assert.Same(land, Assert.Single(draws).Card);
            return land;
        });

        Assert.True(await ActivateDraw(game, you, source, name == Tube ? "4" : "2GU"));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.Equal(name == Tube, land.IsTapped);
        Assert.Equal(1, game.Services.LandDrops.DropsUsedThisTurn(you));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AllThreeTubeActivationsWorkInOneGame(int seats, bool alreadyBlocked)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var artifact = (Permanent)game.Place(foe, "Sol Ring");
        var attacker = (Permanent)game.Place(you, "Grizzly Bears");
        var blocker = (Permanent)game.Place(foe, "Wall of Stone");
        attacker.ClearSummoningSickness();
        game.SetTurn(you);
        var tube = (Permanent)await ScenarioKit.Cast(game, you, Tube, "1");
        await game.ResolveAsync();
        game.AddMana(you, "2");
        Assert.True(await game.ActivateAsync(you, Ability(tube, effect => effect is EffectDef.PutCounters), artifact));
        Assert.True(tube.IsTapped);
        await game.ResolveAsync();
        Assert.Equal(2, artifact.Counters.Count(CounterType.Charge));

        game.Script(you).QueueAttackers(new CombatPlan([new(attacker, foe)]));
        if (alreadyBlocked) game.Script(foe).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        var step = alreadyBlocked ? StepStateType.DeclareBlockers : StepStateType.DeclareAttackers;
        game.Script(you).QueuePriorityAt(step, _ =>
        {
            Assert.Equal(alreadyBlocked, game.Game.Combat!.IsBlocked(attacker));
            game.AddMana(you, "3");
            game.Script(you).QueueTargets([attacker]);
            return new PriorityAction.ActivateAbility(Ability(tube, effect => effect is EffectDef.RestrictCombat), []);
        });
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.False(BlockLegality.CanBlock(blocker, attacker, game.Services.Effects));
            Assert.Equal(alreadyBlocked, game.Game.Combat!.IsBlocked(attacker));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you, turn: 2);
        Assert.Equal(alreadyBlocked ? 20 : 18, foe.LifeTotal);
        Assert.True(tube.IsTapped);
        Assert.Equal(ZoneType.Battlefield, blocker.Zone);

        await game.RunTurnAsync(you, turn: 3);
        game.SetTurn(you, turn: 3);
        var land = (Permanent)you.Zones.Library.CardsView[0];
        game.Script(you).QueueFromHand(land);
        Assert.True(await ActivateDraw(game, you, tube));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.True(land.IsTapped);
        Assert.Empty(CardPlayability.RefusedIn([Tube, Gretchen], EmbeddedCardRepository.Shared, seats));
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, true, true)]
    public async Task AReplacedDrawStillOffersOnlyEligibleCardsInPrivate(int seats, bool hasLand, bool decline)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var bear = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var land = hasLand ? game.Place(you, "Island", ZoneType.Hand) : null;
        var tube = (Permanent)game.Place(you, Tube);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var draws = game.Record<CardDrawnEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (draw, _) => draw.Player == you, (_, _) => null, oneShot: true));
        if (land is not null)
        {
            game.Script(you).QueueFromHand(options =>
            {
                Assert.Same(land, Assert.Single(options));
                return decline ? null : land;
            });
        }
        Assert.True(await ActivateDraw(game, you, tube));
        await game.ResolveAsync();

        Assert.Empty(draws);
        Assert.Equal(ZoneType.Hand, bear.Zone);
        var choices = log.Entries.Select(entry => entry.Decision)
            .Where(decision => decision.Context.Reason == DecisionReason.FromHand).ToArray();
        if (land is null) Assert.Empty(choices);
        else
        {
            var choice = Assert.Single(choices);
            Assert.Equal(Single, choice.Context.Prompt);
            Assert.Equal(decline ? ZoneType.Hand : ZoneType.Battlefield, land.Zone);
            if (decline) Assert.All(game.Players.Skip(1), viewer => Assert.False(SeatCardView.Of(viewer, land).MayKnowFace));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopiesUseTheirOwnControllersWhenTheSourceChangesHandsAndLeaves(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var other = game.Bob;
        var tube = (Permanent)game.Place(you, Tube);
        var yours = you.Zones.Library.CardsView[0];
        var theirs = other.Zones.Library.CardsView[0];
        game.Script(you).QueueFromHand(yours);
        game.Script(other).QueueFromHand(theirs);
        var draws = game.Record<CardDrawnEvent>();
        Assert.True(await ActivateDraw(game, you, tube));
        using (game.Game.EnterScope())
            OntoTheStack.CopyActivation(game.Services.Stack, Assert.IsType<StackActivation>(game.Services.Stack.Top),
                other, game.Services.EventBus);
        tube.ChangeController(other);
        game.Leave(tube, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(new[] { other, you }, draws.Select(draw => draw.Player));
        Assert.Contains(yours, you.Zones.Battlefield.CardsView);
        Assert.Contains(theirs, other.Zones.Battlefield.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAnimatedTubeMustWaitToTap(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var tube = (Permanent)await ScenarioKit.Cast(game, game.Alice, Tube, "1");
        await game.ResolveAsync();
        Assert.True(tube.HasSummoningSickness);
        game.Services.Effects.Register(TypeEffects.AddType(tube, CardType.Creature));
        Assert.True(tube.IsEffectivelyCreature());
        Assert.False(await ActivateDraw(game, game.Alice, tube));
        Assert.False(tube.IsTapped);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsTakeTheEndStepAndPutInTheMissingColor(int seats, bool shipped)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var tube = (Permanent)game.Place(you, Tube);
        game.Place(you, "Forest");
        game.Place(you, "Forest", ZoneType.Hand);
        var missing = game.Place(you, "Island", ZoneType.Hand);
        game.SetTurn(game.Players[^1], StepStateType.End);
        game.AddMana(you, "4");
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Default", 618, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(Ability(tube, effect => effect is EffectDef.Instructions), action.Ability);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, missing.Zone);
        Assert.True(((Permanent)missing).IsTapped);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 100)]
    public async Task TheSingleEntryOffersAllCurrentLandsInOnePrivateChoice(int seats, int count)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Tube);
        var lands = Enumerable.Range(0, count - 1).Select(_ => game.Place(you, "Forest", ZoneType.Hand)).ToArray();
        var drawn = you.Zones.Library.CardsView[0];
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(you).QueueFromHand(options =>
        {
            Assert.Equal(count, options.Count);
            Assert.Contains(drawn, options);
            Assert.All(lands, land => Assert.Contains(land, options));
            return drawn;
        });

        Assert.True(await ActivateDraw(game, you, source));
        await game.ResolveAsync();

        var choice = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseOne<ICard>>(),
            decision => decision.Context.Reason == DecisionReason.FromHand);
        Assert.Same(you, choice.For);
        Assert.Equal(Single, choice.Context.Prompt);
        Assert.Equal(ZoneType.Battlefield, drawn.Zone);
        Assert.All(lands, land => Assert.Equal(ZoneType.Hand, land.Zone));
    }

    [Theory]
    [InlineData(Draw, true)]
    [InlineData("{4}, {T}: Draw a card, then you may put a land card from your hand onto the battlefield tapped.", true)]
    [InlineData("{4}, {T}: Draw a card, then you may put a land card from your hand onto the battlefield tapped. Draw a card.", false)]
    public async Task BothPrintedJoinsRoundTripAndUseTheSameGame(string words, bool accepted)
    {
        using var game = Table(2);
        var family = new ActivatedDrawThenHandEntryFamily();
        var card = new CardEntity { Name = "Entry artifact", TypeLine = "Artifact", ManaCost = "{1}", OracleText = words };
        var reading = family.Read(card, words);
        if (!accepted)
        {
            Assert.Null(reading);
            return;
        }
        Assert.NotNull(reading);
        Assert.Equal(words, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
        var definition = CardDefinition.Artifact(card.Name, "{1}").WithAbility(family.Define(reading)!.Value[0]).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var land = (Permanent)game.Alice.Zones.Library.CardsView[0];
        game.Script(game.Alice).QueueFromHand(options => Assert.Single(options));
        Assert.True(await ActivateDraw(game, game.Alice, source));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.True(land.IsTapped);
    }

    private static ActivatedAbility Ability(Permanent source, Func<EffectDef, bool> matches) =>
        Assert.Single(source.Abilities.OfType<ActivatedAbility>(), ability =>
            ability.Definition is ActivatedAbilityDef frame && matches(frame.Effect));

    private static Task<bool> ActivateDraw(TestGame game, Player you, Permanent source, string mana = "4")
    {
        game.AddMana(you, mana);
        return game.ActivateAsync(you, Ability(source, effect => effect is EffectDef.Instructions));
    }

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        return new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
    }
}
