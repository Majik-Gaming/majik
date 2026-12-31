using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class JoinedKeywordActionCardGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Copy Catchers", 1), Validates("Copy Catchers", 2)]
    public async Task CatchersCanDeclineAndMadeCopiesWatchTheNextSurveil(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var you = game.Alice;
        var catcher = Put(game, you, "Copy Catchers");
        Assert.True(catcher.HasEffectiveKeyword("Flying"));
        var lands = Enumerable.Range(0, 4).Select(_ => (Permanent)game.Place(you, "Island")).ToArray();

        game.Script(you).QueueYesNo(false);
        await Look(game, you, scry: false);
        Assert.Empty(Copies());
        Assert.All(lands, land => Assert.False(land.IsTapped));

        game.Script(you).QueueYesNo(true);
        await Look(game, you, scry: false);
        var copy = Assert.Single(Copies());
        Assert.True(copy.HasEffectiveKeyword("Flying"));
        Assert.Equal(2, lands.Count(land => land.IsTapped));

        var resolutions = game.Record<StackObjectResolvedEvent>();
        game.Script(you).QueueYesNo(false);
        game.Script(you).QueueYesNo(true);
        await Look(game, you, scry: false);
        Assert.Single(resolutions, evt => evt.StackObject is TriggeredAbility ability && ability.Source == catcher);
        Assert.Single(resolutions, evt => evt.StackObject is TriggeredAbility ability && ability.Source == copy);
        Assert.Equal(2, Copies().Length);
        Assert.Contains(copy, Copies());
        Assert.All(lands, land => Assert.True(land.IsTapped));

        Permanent[] Copies() => you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsToken && card.Name == catcher.Name).ToArray();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Denzilore Fatehold", 1), Validates("Denzilore Fatehold", 2), Validates("Denzilore Fatehold", 3)]
    public async Task DenziloreCanFlashInAndBothLooksGiveCountersOnlyToItsCreatures(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var you = game.Alice;
        var foe = game.Players[^1];
        var ally = (Permanent)game.Place(you, "Grizzly Bears");
        var other = (Permanent)game.Place(foe, "Grizzly Bears");
        var stone = (Permanent)game.Place(you, "Mind Stone");
        var sphinx = Put(game, you, "Denzilore Fatehold", ZoneType.Hand);
        game.SetTurn(foe);
        game.AddMana(you, "{1}{W}{U}{U}");

        var reversed = game.Record<CastReversedEvent>();
        Assert.True(await game.CastAsync(you, sphinx), string.Join("; ", reversed.Select(evt => evt.Reason)));
        await game.ResolveAsync();
        Assert.True(sphinx.HasEffectiveKeyword("Flying"));

        await Look(game, foe, scry: true);
        Assert.Equal(0, Plus(sphinx));
        await Look(game, you, scry: true);
        Assert.Equal(1, Plus(sphinx));
        Assert.Equal(1, Plus(ally));
        await Look(game, you, scry: false);
        Assert.Equal(2, Plus(sphinx));
        Assert.Equal(2, Plus(ally));
        Assert.Equal(0, Plus(other));
        Assert.Equal(0, Plus(stone));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [Validates("Hollowhenge Scavenger", 1)]
    public async Task ScavengerGainsLifeOnlyAfterACreatureHasDiedThisTurn(int seats, bool died)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var you = game.Alice;
        game.SetTurn(you);
        var victim = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        game.Leave(victim, died ? ZoneType.Graveyard : ZoneType.Exile);
        var life = you.LifeTotal;
        game.Enter(you, "Hollowhenge Scavenger");
        await game.ResolveAsync();

        Assert.Equal(life + (died ? 5 : 0), you.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Mesmerizing Dose", 1), Validates("Mesmerizing Dose", 2), Validates("Mesmerizing Dose", 3)]
    public async Task DoseTapsBeforeProliferatingAndHoldsTheCreatureUntilTheAuraLeaves(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var you = game.Alice;
        var foe = game.Players[^1];
        var held = (Permanent)game.Place(foe, "Grizzly Bears");
        var free = (Permanent)game.Place(foe, "Hill Giant");
        held.Counters.Add(CounterType.PlusOnePlusOne, 1);
        game.Place(foe, "Forest", ZoneType.Library);
        game.Place(foe, "Forest", ZoneType.Library);
        var dose = Put(game, you, "Mesmerizing Dose", ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "{1}{U}{U}");
        game.Script(you).QueueChoice(options =>
        {
            Assert.True(held.IsTapped);
            return [Assert.Single(options, candidate => ReferenceEquals(held, candidate))];
        });

        Assert.True(await game.CastAsync(you, dose, held),
            string.Join(Environment.NewLine, game.Script(you).ActionsReversed));
        await game.ResolveAsync();
        Assert.Same(held, dose.AttachedTo);
        Assert.True(held.IsTapped);
        Assert.Equal(2, Plus(held));

        free.Tap();
        await game.RunTurnAsync(foe, turn: 2);
        Assert.True(held.IsTapped);
        Assert.False(free.IsTapped);
        game.Leave(dose, ZoneType.Graveyard);
        await game.RunTurnAsync(foe, turn: 3);
        Assert.False(held.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Proft, Consulting Detective", 1)]
    public async Task ProftOffersEachLookItsOwnPaymentAndPutsTheCounterBeforeDrawing(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var you = game.Alice;
        var proft = Put(game, you, "Proft, Consulting Detective");
        var land = game.Place(you, "Forest", ZoneType.Library);
        var countersAtDraw = new List<int>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => countersAtDraw.Add(Plus(proft)));
        var islands = Enumerable.Range(0, 4).Select(_ => (Permanent)game.Place(you, "Island")).ToArray();

        game.Script(you).QueueYesNo(false);
        game.Script(you).QueueScryDecision(new ScryAction.ScryDecision([], [land]));
        await Look(game, you, scry: true);
        Assert.Equal(0, Plus(proft));
        Assert.Empty(countersAtDraw);
        Assert.All(islands, island => Assert.False(island.IsTapped));

        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueSurveilDecision(new SurveilAction.SurveilDecision([], [land]));
        await Look(game, you, scry: false);
        Assert.Equal(1, Plus(proft));
        Assert.Equal(1, Assert.Single(countersAtDraw));
        Assert.Equal(2, islands.Count(island => island.IsTapped));
        Assert.Same(land, Assert.Single(you.Zones.Hand.CardsView));

        var second = game.Place(you, "Swamp", ZoneType.Library);
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueScryDecision(new ScryAction.ScryDecision([], [second]));
        await Look(game, you, scry: true);
        Assert.Equal(2, Plus(proft));
        Assert.Equal(new[] { 1, 2 }, countersAtDraw);
        Assert.All(islands, island => Assert.True(island.IsTapped));
        Assert.Contains(second, you.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Thoughtbound Phantasm", 1), Validates("Thoughtbound Phantasm", 2), Validates("Thoughtbound Phantasm", 3)]
    public async Task PhantasmCanAttackOnlyAfterItsThirdSurveilCounter(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var you = game.Alice;
        var spirit = Put(game, you, "Thoughtbound Phantasm");
        spirit.ClearSummoningSickness();
        Assert.True(spirit.HasEffectiveKeyword("Defender"));
        await Look(game, you, scry: true);
        Assert.Equal(0, Plus(spirit));
        for (var count = 1; count <= 3; count++)
        {
            Assert.False(BlockLegality.CanAttack(spirit, out _, game.Services.Effects));
            await Look(game, you, scry: false);
            Assert.Equal(count, Plus(spirit));
        }
        Assert.True(BlockLegality.CanAttack(spirit, out _, game.Services.Effects));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [Validates("Ultron, Unlimited", 1), Validates("Ultron, Unlimited", 2), Validates("Ultron, Unlimited", 3)]
    public async Task UltronsAttackConnivesAndItsWatcherOffersOneOptionalRobot(int seats, bool pays)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var you = game.Alice;
        var foe = game.Players[^1];
        var ultron = Put(game, you, "Ultron, Unlimited");
        ultron.ClearSummoningSickness();
        var discarded = game.Place(you, "Grizzly Bears", ZoneType.Library);
        game.Place(you, "Island", ZoneType.Library);
        var island = (Permanent)game.Place(you, "Island");
        Assert.True(ultron.HasEffectiveKeyword("Flying"));
        game.Script(you).QueueAttackers(new CombatPlan([new(ultron, foe)]));
        game.Script(you).QueueYesNo(pays);
        var connives = game.Record<KeywordActionEvent>();

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Graveyard, discarded.Zone);
        Assert.Equal(1, Plus(ultron));
        var action = Assert.Single(connives, evt => evt.Action == KeywordActionFamilies.Connive);
        Assert.Same(ultron, Assert.Single(action.Objects));
        var robots = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(pays ? 1 : 0, robots.Length);
        Assert.Equal(pays, island.IsTapped);
        Assert.All(robots, robot =>
        {
            Assert.True(robot.HasSubtype(CardSubtype.Robot));
            Assert.True(robot.HasSubtype(CardSubtype.Villain));
            Assert.True(robot.HasType(CardType.Artifact));
            Assert.Equal((2, 2), (robot.GetEffectivePower(), robot.GetEffectiveToughness()));
        });
    }

    private static int Plus(Permanent card) => card.Counters.Count(CounterType.PlusOnePlusOne);

    private static Permanent Put(TestGame game, Player player, string name, ZoneType zone = ZoneType.Battlefield) =>
        (Permanent)game.Place(player, name, zone);

    private static async Task Look(TestGame game, Player player, bool scry)
    {
        var operation = scry ? LibraryOperation.Scry : LibraryOperation.Surveil;
        var definition = CardDefinition.Artifact("Library look", "{0}").WithAbility(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.TapSelf()), default,
            new EffectDef.LibraryLook(operation, QuantityDef.Of(1)), TimingDef.AnyTime)).Build();
        var source = (Permanent)game.Place(player, DefinitionBuild.Build(definition, player));
        Assert.True(await game.ActivateAsync(player, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
    }
}
