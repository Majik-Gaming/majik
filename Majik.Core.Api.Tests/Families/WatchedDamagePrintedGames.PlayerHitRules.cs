using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedDamagePrintedGames
{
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

    [Fact]
    [Validates("Fear of Burning Alive", 1)]
    public async Task FearDealsEntryDamageAndChecksDeliriumAgainOnResolution()
    {
        using var game = Table.New(deck: Library, atLeast: 4);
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

    [Fact]
    [Validates("Arm with Aether", 1)]
    public async Task ArmWithAetherGrantsTheOriginalGroupAndTheNewControllerMakesTheChoice()
    {
        using var game = Table.New(deck: Library, atLeast: 4);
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

    private static Card Printed(TestGame game, Player owner, string name)
    {
        if (NamedCardFactory.DeclaredDefinitionOf(name) is not null) return (Card)game.Game.CreateCard(owner, name);
        var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!).Card;
        return (Card)DefinitionBuild.Build(Assert.IsType<GeneratedCard>(generated).Definition, owner);
    }

    private static Permanent Ready(TestGame game, Player owner, string name) =>
        (Permanent)game.Place(owner, Printed(game, owner, name));
}
