using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedDamagePrintedGames
{
    [Fact]
    public async Task DamageToYourselfTriggersAbyssalSpecterButNotHypnoticSpecter()
    {
        using var game = Table.New(deck: Library);
        var abyssal = Ready(game, game.Alice, "Abyssal Specter");
        var hypnotic = Ready(game, game.Alice, "Hypnotic Specter");
        var discarded = game.Place(game.Alice, "Island", ZoneType.Hand);
        var kept = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(discarded);

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(game.Alice, 1, abyssal);
            DamageFunnel.Deal(game.Alice, 1, hypnotic);
        }
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Same(abyssal, firing.Source);
        Assert.Same(game.Alice, firing.TriggeringPlayer);
        await game.ResolveAsync();

        Assert.Equal(18, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, discarded.Zone);
        Assert.Equal(ZoneType.Hand, kept.Zone);
    }

    [Fact]
    public async Task AStolenSourceUsesTheRedirectedPlayerAndKeepsTheFiringAfterItLeaves()
    {
        using var game = Table.New(deck: Library, atLeast: 3);
        var source = Ready(game, game.Alice, "Hypnotic Specter");
        source.ChangeController(game.Bob);
        var remaining = game.Place(game.Alice, "Island", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.Source == source && hit.TargetPlayer == game.Bob,
            (hit, _) => hit with { TargetPlayer = game.Alice }));

        DamageFunnel.Deal(game.Bob, 2, source);
        var firing = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>());
        Assert.Same(game.Alice, firing.TriggeringPlayer);
        Assert.Same(game.Bob, firing.Controller);
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(18, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, remaining.Zone);
    }

    [Fact]
    public async Task ACopyOfTheTriggerKeepsItsDamagedPlayerUnderANewController()
    {
        using var game = Table.New(deck: Library, atLeast: 3);
        var source = Ready(game, game.Alice, "Abyssal Specter");
        var island = game.Place(game.Bob, "Island", ZoneType.Hand);
        var swamp = game.Place(game.Bob, "Swamp", ZoneType.Hand);
        var forest = game.Place(game.Carol, "Forest", ZoneType.Hand);
        DamageFunnel.Deal(game.Bob, 1, source);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
        TriggeredAbility? copy;
        using (game.Game.EnterScope())
            copy = OntoTheStack.TryCopyTrigger(game.Services.Stack, original, game.Carol, game.Services.EventBus);

        Assert.Same(game.Services.Stack.Top, copy);
        Assert.NotNull(copy);
        Assert.Same(game.Carol, copy.Controller);
        Assert.Same(game.Bob, copy.TriggeringPlayer);
        game.Script(game.Bob).QueueFromHand(island);
        game.Script(game.Bob).QueueFromHand(swamp);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, island.Zone);
        Assert.Equal(ZoneType.Graveyard, swamp.Zone);
        Assert.Equal(ZoneType.Hand, forest.Zone);
    }

    [Fact]
    public async Task AConcessionDuringTheDamagedPlayersDiscardChoiceIsSafe()
    {
        using var game = Table.New(deck: Library, atLeast: 3);
        var source = Ready(game, game.Alice, "Abyssal Specter");
        game.Place(game.Bob, "Island", ZoneType.Hand);
        game.Place(game.Bob, "Swamp", ZoneType.Hand);
        var discarded = game.Record<DiscardedEvent>();
        Task? departure = null;
        game.Script(game.Bob).QueueFromHand(options =>
        {
            departure = game.Game.ConcedeWhenNextChecked(game.Bob);
            return options[0];
        });

        DamageFunnel.Deal(game.Bob, 1, source);
        await game.ResolveAsync();
        await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);

        Assert.True(game.Bob.HasLost);
        Assert.False(game.Alice.HasLost);
        Assert.False(game.Carol.HasLost);
        Assert.Empty(discarded);
    }

    [Fact]
    public async Task FranciscoExploresOncePerPlayerHitByThePiratesInThatBatch()
    {
        using var game = Table.New(deck: Library, atLeast: 4);
        var source = Ready(game, game.Alice, "Francisco, Fowl Marauder");
        var ally = new WatchedCreatureFixtures.Creature(Type: CardSubtype.Pirate).Place(game, game.Alice);
        var second = new WatchedCreatureFixtures.Creature(Type: CardSubtype.Pirate).Place(game, game.Alice);
        var before = game.Alice.Zones.Hand.Count;

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(game.Bob, 1, ally, combat: true);
            DamageFunnel.Deal(game.Bob, 2, second, combat: true);
            DamageFunnel.Deal(game.Carol, 1, second, combat: true);
        }
        var firings = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>()
            .Where(firing => firing.Source == source).ToArray();
        Assert.Equal(2, firings.Length);
        Assert.Contains(firings, firing => firing.TriggeringPlayer == game.Bob && firing.TriggeringAmount == 3);
        Assert.Contains(firings, firing => firing.TriggeringPlayer == game.Carol && firing.TriggeringAmount == 1);

        await game.ResolveAsync();
        Assert.Equal(before + 2, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Fear of Burning Alive", 1)]
    public async Task FearDealsEntryDamageAndChecksDeliriumAgainOnResolution(int seats)
    {
        using var game = Table.New(deck: Library, atLeast: seats);
        var source = game.Enter(game.Alice, Printed(game, game.Alice, "Fear of Burning Alive"));
        await game.ResolveAsync();
        Assert.All(game.Players.Where(seat => seat != game.Alice), seat => Assert.Equal(16, seat.LifeTotal));

        foreach (var card in new[] { "Forest", "Lightning Bolt", "Sol Ring" })
            game.Place(game.Alice, card, ZoneType.Graveyard);
        var fourth = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var target = new WatchedCreatureFixtures.Creature(Toughness: 10).Place(game, game.Bob);
        game.Script(game.Alice).QueueTargets([target]);
        DamageFunnel.Deal(game.Bob, 3, source);
        Assert.Single(game.Services.Triggers.WaitingOrDelayed);
        game.Services.Zones.MoveCard(fourth, ZoneType.Graveyard, ZoneType.Exile, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(0, target.MarkedDamage);
    }

    [Fact]
    public async Task AConnectingWurmCanReturnItselfAfterTakingLethalDamage()
    {
        using var game = Table.New(deck: Library);
        var wurm = Ready(game, game.Alice, "Charnelhoard Wurm");
        var blocker = new WatchedCreatureFixtures.Creature().Place(game, game.Bob);

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(wurm, 6, blocker, combat: true);
            DamageFunnel.Deal(game.Bob, 2, wurm, combat: true);
        }
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, wurm.Zone);
        game.Script(game.Alice).QueueTargets([wurm]);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, wurm.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Arm with Aether", 1)]
    public async Task ArmWithAetherGrantsTheOriginalGroupAndTheNewControllerMakesTheChoice(int seats)
    {
        using var game = Table.New(deck: Library, atLeast: seats);
        var bearer = new WatchedCreatureFixtures.Creature().Place(game, game.Alice);
        var spell = game.Place(game.Alice, Printed(game, game.Alice, "Arm with Aether"), ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{U}");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        var late = new WatchedCreatureFixtures.Creature().Place(game, game.Alice);
        var target = new WatchedCreatureFixtures.Creature().Place(game, game.Alice);
        DamageFunnel.Deal(game.Bob, 1, late);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        bearer.ChangeController(game.Bob);
        DamageFunnel.Deal(game.Alice, 1, bearer);
        Assert.Same(game.Alice, Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>()).TriggeringPlayer);
        game.Script(game.Bob).QueueTargets([target]);
        game.Script(game.Bob).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, target.Zone);
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
    }

    [Fact]
    public async Task InfectCountsAsDamageAndThePoisonTriggerCanFinishTheGame()
    {
        using var game = Table.New(deck: Library, atLeast: 3);
        var viper = Ready(game, game.Alice, "Marsh Viper");
        viper.AddAbility(new KeywordAbility("Infect", viper, game.Alice));
        game.Bob.AddPoisonCounters(7);

        DamageFunnel.Deal(game.Bob, 1, viper);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(8, game.Bob.PoisonCounters);
        Assert.Single(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();

        Assert.Equal(10, game.Bob.PoisonCounters);
        Assert.True(game.Bob.HasLost);
        Assert.False(game.Carol.HasLost);
    }

    [Theory]
    [InlineData("Barbed Shocker")]
    [InlineData("Skullknocker Ogre")]
    public async Task AnEmptyHandDoesNotSupplyCardsToRedraw(string name)
    {
        using var game = Table.New(deck: Library);
        var source = Ready(game, game.Alice, name);
        var draws = game.Record<CardDrawnEvent>();
        DamageFunnel.Deal(game.Bob, 2, source);
        await game.ResolveAsync();
        Assert.Empty(draws);
    }

    [Fact]
    public async Task DoubleStrikeOffersWarrenInstigatorsChoiceAtEachDamageStep()
    {
        using var game = Table.New(deck: Library);
        var instigator = Ready(game, game.Alice, "Warren Instigator");
        var first = game.Place(game.Alice, "Goblin Piker", ZoneType.Hand);
        var second = game.Place(game.Alice, "Goblin Piker", ZoneType.Hand);
        var seen = game.Record<CombatDamageDealtEvent>();
        instigator.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(instigator, game.Bob)]));
        game.Script(game.Alice).QueueFromHand(_ =>
        {
            Assert.Single(seen);
            return first;
        });
        game.Script(game.Alice).QueueFromHand(_ =>
        {
            Assert.Equal(2, seen.Count);
            Assert.Equal(ZoneType.Battlefield, first.Zone);
            return second;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
    }

    [Fact]
    public async Task SoltariOnlyTargetsTheHitPlayersEnchantmentsAndRechecksTheirController()
    {
        using var game = Table.New(deck: Library, atLeast: 3);
        var source = Ready(game, game.Alice, "Soltari Visionary");
        var otherSeat = game.Place(game.Carol, "Coastal Piracy");
        DamageFunnel.Deal(game.Bob, 1, source);
        await game.ResolveAsync();
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(ZoneType.Battlefield, otherSeat.Zone);

        var chosen = (Permanent)game.Place(game.Bob, "Coastal Piracy");
        game.Script(game.Alice).QueueTargets([chosen]);
        DamageFunnel.Deal(game.Bob, 1, source);
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(game.Alice)));
        chosen.ChangeController(game.Carol);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, chosen.Zone);
    }

    private static Card Printed(TestGame game, Player owner, string name)
    {
        if (NamedCardFactory.DeclaredDefinitionOf(name) is not null) return (Card)game.Game.CreateCard(owner, name);
        var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!).Card;
        return (Card)DefinitionBuild.Build(Assert.IsType<GeneratedCard>(generated).Definition, owner);
    }

    private static Permanent Ready(TestGame game, Player owner, string name) =>
        (Permanent)game.Place(owner, Printed(game, owner, name));
}
