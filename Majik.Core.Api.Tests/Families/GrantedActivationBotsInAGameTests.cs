using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What both bots do with an ability that an Aura, an Equipment or a creature gives: whose permanent gets it,
/// which one, and when the ability is worth its price.</summary>
[WholeCards.OwnCardRows("where each bot puts the card, not what its line does")]
public sealed class GrantedActivationBotsInAGameTests
{
    public static IEnumerable<object[]> Stoppers() =>
        from name in new[] { "Immobilizing Ink", "Singing Bell Strike", "Ringing Strike Mastery", "Compulsory Rest" }
        from desktop in new[] { false, true }
        select new object[] { name, desktop };

    [Theory, MemberData(nameof(Stoppers))]
    public async Task AnAuraThatStopsACreatureStopsAnOpponents(string name, bool desktop)
    {
        using var game = Board("Craw Wurm", "Wall of Stone", "Metallic Sliver");
        var aura = InHand(game, name);
        var bot = Seat(game, desktop);
        // With only its own creatures to stop, it keeps the card.
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        var victim = Ready(game, game.Bob, "Hill Giant");
        Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.True(await game.CastAsync(game.Alice, aura));
        await game.ResolveAsync();

        Assert.Same(victim, aura.AttachedTo);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task AnAuraThatShrinksKillsAnOpponentsElseArmsItsOwn(bool desktop, bool killable)
    {
        using var game = Board("Craw Wurm", "Wall of Stone");
        var theirs = Ready(game, game.Bob, killable ? "Mons's Goblin Raiders" : "Hill Giant");
        var aura = InHand(game, "Foul Presence");
        Seat(game, desktop);
        Assert.True(await game.CastAsync(game.Alice, aura));
        await game.ResolveAsync();

        Assert.Equal(!killable, theirs.IsPresentOnBattlefield);
        if (!killable) Assert.Same(game.Alice, (aura.AttachedTo as Permanent)?.Controller);
    }

    public static IEnumerable<object[]> Gifts() =>
        from row in new[]
        {
            // A creature that attacks for six doesn't stay home to deal 1.
            ("Hermetic Study", "Wall of Stone"), ("Presence of Gond", "Wall of Stone"), ("Viridian Longbow", "Metallic Sliver or Wall of Stone"),
            // Damage equal to its power, and a boost, are for the strong attacker.
            ("Burning Anger", "Craw Wurm"), ("Dragon Mantle", "Craw Wurm"),
            // The Swamp is the only source of black mana.
            ("Barbed Field", "Forest"), ("Leafdrake Roost", "Forest"),
        }
        from desktop in new[] { false, true }
        select new object[] { row.Item1, row.Item2, desktop };

    [Theory, MemberData(nameof(Gifts))]
    public async Task AGiftGoesWhereItCostsTheLeast(string name, string bearer, bool desktop)
    {
        using var game = Board("Craw Wurm", "Wall of Stone", "Metallic Sliver", "Swamp", "Forest", "Forest");
        Ready(game, game.Bob, "Hill Giant");
        var equipment = name == "Viridian Longbow";
        var gift = equipment ? Ready(game, game.Alice, name) : InHand(game, name);
        Seat(game, desktop);
        Assert.True(equipment
            ? await game.ActivateAsync(game.Alice, Assert.Single(gift.Abilities.OfType<EquipActivatedAbility>()))
            : await game.CastAsync(game.Alice, gift));
        await game.ResolveAsync();

        var host = Assert.IsAssignableFrom<Permanent>(gift.AttachedTo);
        Assert.Same(game.Alice, host.Controller);
        Assert.Contains(host.Name, bearer.Split(" or "));
    }

    // CR 602.5: without the ban the Wall is the better bearer (see above); with it, only the Wurm can use the gift.
    [Theory]
    [InlineData("Hermetic Study", false)]
    [InlineData("Hermetic Study", true)]
    [InlineData("Viridian Longbow", false)]
    [InlineData("Viridian Longbow", true)]
    public async Task AGiftGoesWhereItMayBeUsed(string name, bool desktop)
    {
        using var game = Board("Craw Wurm", "Wall of Stone");
        var wall = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(creature => creature.Name == "Wall of Stone");
        var arrest = (Permanent)game.Place(game.Bob, "Arrest");
        arrest.AttachTo(wall);
        game.CheckStateBasedActions();
        Assert.True(game.Services.Effects.HasActivationRestriction(wall));
        var equipment = name == "Viridian Longbow";
        var gift = equipment ? Ready(game, game.Alice, name) : InHand(game, name);
        Seat(game, desktop);
        Assert.True(equipment
            ? await game.ActivateAsync(game.Alice, Assert.Single(gift.Abilities.OfType<EquipActivatedAbility>()))
            : await game.CastAsync(game.Alice, gift));
        await game.ResolveAsync();

        Assert.Equal("Craw Wurm", Assert.IsAssignableFrom<Permanent>(gift.AttachedTo).Name);
    }

    [Theory]
    [InlineData(false, 20)]
    [InlineData(true, 20)]
    [InlineData(false, 8)]
    public async Task NoCreatureIsGivenUpForThreeLife(bool desktop, int life)
    {
        using var game = Board("Darkheart Sliver", "Craw Wurm");
        game.Alice.LifeTotal = life;
        Assert.IsType<PriorityAction.PassAction>(
            await Seat(game, desktop).ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    // The bearer's card says "Destroy target permanent" in the ability it gives. A given tap is not that ability.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task OnlyARemovalDoomsItsTarget(bool desktop, bool removal)
    {
        using var game = Board("Hibernation Sliver");
        var target = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single();
        var necrotic = Ready(game, game.Bob, "Necrotic Sliver");
        Ready(game, game.Bob, "Telekinetic Sliver");
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "{C}{C}{C}");
        var ability = necrotic.Abilities.OfType<ActivatedAbility>().Single(given =>
            given.Label?.Contains(removal ? "Destroy target" : "Tap target", StringComparison.Ordinal) == true);
        Assert.True(await game.ActivateAsync(game.Bob, ability, target));

        Assert.Equal(removal, SacrificeSituation.IsDoomed(target));
        var action = await Seat(game, desktop).ChoosePriorityActionAsync(game.Context(game.Alice));
        const string back = "Pay 2 life: Return this permanent to its owner's hand.";
        Assert.Equal(removal, action is PriorityAction.ActivateAbility { Ability: ActivatedAbility { Label: back } });
        if (action is not PriorityAction.ActivateAbility saving) return;
        // One return is enough: the life is not paid again while it waits.
        Assert.True(await game.ActivateAsync(game.Alice, saving.Ability));
        action = await Seat(game, desktop).ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.False(action is PriorityAction.ActivateAbility { Ability: ActivatedAbility { Label: back } });
    }

    [Fact]
    public async Task ATapNeedsABlockerItTakesOutOfTheWay()
    {
        using var game = Board("Telekinetic Sliver", "Metallic Sliver", "Craw Wurm");
        var bot = Seat(game, desktop: false);
        Ready(game, game.Bob, "Forest");
        var tapped = Ready(game, game.Bob, "Colossal Dreadmaw");
        tapped.Tap();
        // A land blocks nothing, and the big creature is tapped already.
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        var blocker = Ready(game, game.Bob, "Grizzly Bears");
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.True(await game.ActivateAsync(game.Alice, action.Ability));
        // The next one doesn't aim at the creature that is about to be tapped.
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        await game.ResolveAsync();

        Assert.True(blocker.IsTapped);
    }

    [Fact]
    public async Task TheOnlyAttackerDoesNotTapItselfForItsAbility()
    {
        using var game = Board("Telekinetic Sliver");
        Ready(game, game.Bob, "Grizzly Bears");
        Assert.IsType<PriorityAction.PassAction>(
            await Seat(game, desktop: false).ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    private static TestGame Board(params string[] permanents)
    {
        var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]), new TestSeat(Deck: ["Island", "Island"]));
        foreach (var name in permanents) Ready(game, game.Alice, name);
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        return game;
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        game.CheckStateBasedActions();
        return permanent;
    }

    private static Permanent InHand(TestGame game, string name)
    {
        game.AddMana(game.Alice, "{W}{W}{U}{U}{B}{B}{R}{R}{G}{G}{C}{C}");
        return (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
    }

    private static IPlayerAgent Seat(TestGame game, bool desktop)
    {
        IPlayerAgent bot = desktop
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 17))
            : new HeuristicBotAgent();
        if (game.Alice.ManaPool.Total == 0) game.AddMana(game.Alice, "{C}{C}{C}{C}");
        game.SetAgent(game.Alice, bot);
        return bot;
    }
}
