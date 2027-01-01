using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Both bots price what aiming at a watched object sets off (CR 603.2): each board plays differently without the
/// watcher, except where the price is worth paying.</summary>
public sealed class BecomesTheTargetBotTests
{
    public static TheoryData<int, bool, bool> Boards
    {
        get
        {
            var data = new TheoryData<int, bool, bool>();
            foreach (var seats in new[] { 2, 4 })
                foreach (var client in new[] { false, true })
                    foreach (var watched in new[] { false, true }) data.Add(seats, client, watched);
            return data;
        }
    }

    private static TestGame Table(int seats, bool client, out IPlayerAgent bot)
    {
        var game = BecomesTheTargetInAGameTests.Table(seats);
        bot = client ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 7, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return game;
    }

    private static async Task<PriorityAction> Priority(TestGame game, IPlayerAgent bot)
    {
        game.AddMana(game.Alice, "RRRBBB");
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        var context = game.Context(game.Alice);
        using var scope = game.Game.EnterScope();
        return await bot.ChoosePriorityActionAsync(context);
    }

    // Horobi: a counter on the bot's own creature would destroy it, so its trigger removes the best opposing one.
    [Theory]
    [MemberData(nameof(Boards))]
    public async Task ATriggerThatHelpsItsTargetIsTurnedOnTheOpponentBesideHorobi(int seats, bool client, bool watched)
    {
        using var game = Table(seats, client, out _);
        var them = game.Players[^1];
        var mine = BecomesTheTargetInAGameTests.Put(game, game.Alice, "Grizzly Bears");
        var angel = BecomesTheTargetInAGameTests.Put(game, them, "Serra Angel");
        var horobi = watched ? BecomesTheTargetInAGameTests.Put(game, them, "Horobi, Death's Wail") : null;
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);

        var dancer = (Permanent)game.Enter(game.Alice, "Satyr Grovedancer");
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Battlefield, ZoneType.Battlefield), (mine.Zone, dancer.Zone));
        // One of theirs dies to the counter: Horobi is a creature as well.
        if (horobi is not null)
            Assert.Single(new[] { angel, horobi }, creature => creature.Zone == ZoneType.Graveyard);
        else
            Assert.Equal(1, mine.Counters.Count(CounterType.PlusOnePlusOne)
                + dancer.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // Only the bot's own creatures can be named and Horobi destroys whichever is: the choice is still made (CR 603.3d).
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AForcedChoiceAmongRuinedCandidatesIsStillMade(int seats, bool client)
    {
        using var game = Table(seats, client, out _);
        var bears = BecomesTheTargetInAGameTests.Put(game, game.Alice, "Grizzly Bears");
        var horobi = BecomesTheTargetInAGameTests.Put(game, game.Alice, "Horobi, Death's Wail");
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);

        var dancer = (Permanent)game.Enter(game.Alice, "Satyr Grovedancer");
        await game.ResolveAsync();

        Assert.Single(new[] { bears, dancer, horobi }, creature => creature.Zone == ZoneType.Graveyard);
    }

    // Wild Defiance: three damage no longer kills their 2/2, so the creature-only spell stays in hand.
    [Theory]
    [MemberData(nameof(Boards))]
    public async Task DamageThatNoLongerKillsIsHeld(int seats, bool client, bool watched)
    {
        using var game = Table(seats, client, out var bot);
        var them = game.Players[^1];
        var bears = BecomesTheTargetInAGameTests.Put(game, them, "Grizzly Bears");
        if (watched) BecomesTheTargetInAGameTests.Put(game, them, "Wild Defiance");
        var strangle = game.Place(game.Alice, "Strangle", ZoneType.Hand);

        var action = await Priority(game, bot);

        if (watched) Assert.IsType<PriorityAction.PassAction>(action);
        else Assert.Same(strangle, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.Equal(ZoneType.Battlefield, bears.Zone);
    }

    // Leyline of Combustion: at two life, aiming at their permanent loses the game.
    [Theory]
    [MemberData(nameof(Boards))]
    public async Task RemovalIsHeldWhenTheLeylineWouldBeLethal(int seats, bool client, bool watched)
    {
        using var game = Table(seats, client, out var bot);
        var them = game.Players[^1];
        BecomesTheTargetInAGameTests.Put(game, them, "Serra Angel");
        if (watched) BecomesTheTargetInAGameTests.Put(game, them, "Leyline of Combustion");
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        game.Alice.LifeTotal = 2;

        var action = await Priority(game, bot);

        if (watched) Assert.IsType<PriorityAction.PassAction>(action);
        else Assert.Same(murder, Assert.IsType<PriorityAction.CastSpell>(action).Card);
    }

    // Shapers' Sanctuary: a card to them is a price worth paying for their best creature.
    [Theory]
    [MemberData(nameof(Boards))]
    public async Task RemovalIsStillCastWhenItOnlyDrawsThemACard(int seats, bool client, bool watched)
    {
        using var game = Table(seats, client, out var bot);
        var them = game.Players[^1];
        BecomesTheTargetInAGameTests.Put(game, them, "Serra Angel");
        if (watched) BecomesTheTargetInAGameTests.Put(game, them, "Shapers' Sanctuary");
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);

        var action = await Priority(game, bot);

        Assert.Same(murder, Assert.IsType<PriorityAction.CastSpell>(action).Card);
    }

    // Silverfur Partisan: the bot's own instant is worth a Wolf on its Wolf, and nothing on the creatures beside it, one of which it would pick otherwise.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheBotsOwnSpellGoesWhereItPays(int seats, bool client)
    {
        using var game = Table(seats, client, out _);
        BecomesTheTargetInAGameTests.Put(game, game.Alice, "Grizzly Bears");
        BecomesTheTargetInAGameTests.Put(game, game.Alice, "Child of Night");
        BecomesTheTargetInAGameTests.Put(game, game.Alice, "Silverfur Partisan");
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(growth, [])));
        await game.ResolveAsync();

        Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
    }

    public static TheoryData<int, bool, string, string, bool> Returns
    {
        get
        {
            var data = new TheoryData<int, bool, string, string, bool>();
            foreach (var seats in new[] { 2, 4 })
                foreach (var client in new[] { false, true })
                    foreach (var (mine, spell, returns) in new[]
                    {
                        ("Grizzly Bears", "Lightning Bolt", true), ("Serra Angel", "Murder", true), ("Serra Angel", "Pacifism", true),
                        ("Serra Angel", "Lightning Bolt", false), ("Serra Angel", "Giant Growth", false),
                        ("token", "Lightning Bolt", false), ("token", "Giant Growth", false),
                    }) data.Add(seats, client, mine, spell, returns);
            return data;
        }
    }

    // Cloud Cover: a card the spell would take is saved; one it would leave, and a token (CR 111.8), stay where they are.
    [Theory]
    [MemberData(nameof(Returns))]
    public async Task CloudCoverTakesBackOnlyACardThatWouldBeLost(int seats, bool client, string mine, string spell, bool returns)
    {
        using var game = Table(seats, client, out _);
        var them = game.Players[^1];
        BecomesTheTargetInAGameTests.Put(game, game.Alice, "Cloud Cover");
        if (mine == "token")
        {
            game.Enter(game.Alice, "Attended Knight");
            await game.ResolveAsync();
        }
        else BecomesTheTargetInAGameTests.Put(game, game.Alice, mine);
        var creature = game.Alice.Zones.Battlefield.CardsView.OfType<Creature>().Single(card => mine != "token" || card.IsToken);
        game.SetTurn(them);

        await BecomesTheTargetInAGameTests.Cast(game, them, spell, creature);
        await game.ResolveAsync();

        Assert.Equal(returns ? 1 : 0, game.Alice.Zones.Hand.CardsView.Count);
        if (!returns && spell == "Giant Growth") Assert.True(creature.IsPresentOnBattlefield);
    }

    public static TheoryData<int, bool, string, string?> Helpful
    {
        get
        {
            var data = new TheoryData<int, bool, string, string?>();
            foreach (var seats in new[] { 2, 4 })
                foreach (var client in new[] { false, true })
                    foreach (var help in new[] { "Rancor", "Bonesplitter" })
                        foreach (var watcher in new[] { null, "Horobi, Death's Wail", "Cowardice", "Glyph Keeper" })
                            data.Add(seats, client, help, watcher);
            return data;
        }
    }

    // An Aura spell and an equip ability that could only go on the bot's own creature, which the aim would cost it.
    [Theory]
    [MemberData(nameof(Helpful))]
    public async Task HelpForItsOwnCreatureIsHeldWhereTheAimWouldCostIt(int seats, bool client, string help, string? watcher)
    {
        using var game = Table(seats, client, out var bot);
        // Glyph Keeper counters what aims at itself; the others watch the creature beside them.
        if (watcher != "Glyph Keeper") BecomesTheTargetInAGameTests.Put(game, game.Alice, "Grizzly Bears");
        if (watcher is not null) BecomesTheTargetInAGameTests.Put(game, game.Alice, watcher);
        game.Place(game.Alice, help, help == "Rancor" ? ZoneType.Hand : ZoneType.Battlefield);
        game.AddMana(game.Alice, "GG");

        var action = await Priority(game, bot);

        if (watcher is not null) Assert.IsType<PriorityAction.PassAction>(action);
        else if (help == "Rancor") Assert.IsType<PriorityAction.CastSpell>(action);
        else Assert.IsType<PriorityAction.ActivateAbility>(action);
    }

    // CR 603.2: removal goes to the creature that does not counter it, and is held when only the counter stands there.
    [Theory]
    [InlineData(2, false, true)]
    [InlineData(2, true, true)]
    [InlineData(4, false, true)]
    [InlineData(4, true, true)]
    [InlineData(2, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, false, false)]
    [InlineData(4, true, false)]
    public async Task RemovalIsNotSpentOnACreatureThatCountersIt(int seats, bool client, bool another)
    {
        using var game = Table(seats, client, out var bot);
        var them = game.Players[^1];
        var glasskite = BecomesTheTargetInAGameTests.Put(game, them, "Jetting Glasskite");
        var bears = another ? BecomesTheTargetInAGameTests.Put(game, them, "Grizzly Bears") : null;
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);

        var action = await Priority(game, bot);

        if (bears is null)
        {
            Assert.IsType<PriorityAction.PassAction>(action);
            return;
        }
        Assert.Same(murder, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.Equal((ZoneType.Graveyard, ZoneType.Battlefield), (bears.Zone, glasskite.Zone));
    }

    // Livewire Lash: its creature's controller aims 2 damage back, which takes a player's last 2 life.
    [Theory]
    [MemberData(nameof(Boards))]
    public async Task RemovalIsHeldWhenTheShotBackWouldBeLethal(int seats, bool client, bool watched)
    {
        using var game = Table(seats, client, out var bot);
        var them = game.Players[^1];
        var bears = BecomesTheTargetInAGameTests.Put(game, them, "Grizzly Bears");
        if (watched) BecomesTheTargetInAGameTests.Put(game, them, "Livewire Lash").AttachTo(bears);
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        game.Alice.LifeTotal = 2;

        var action = await Priority(game, bot);

        if (watched) Assert.IsType<PriorityAction.PassAction>(action);
        else Assert.Same(murder, Assert.IsType<PriorityAction.CastSpell>(action).Card);
    }

    // Diffusion Sliver: the spell is cast only with the two more it will be asked for.
    [Theory]
    [InlineData(2, false, "B", false)]
    [InlineData(2, true, "B", false)]
    [InlineData(4, false, "B", false)]
    [InlineData(4, true, "B", false)]
    [InlineData(2, false, "BBBBB", true)]
    [InlineData(2, true, "BBBBB", true)]
    [InlineData(4, false, "BBBBB", true)]
    [InlineData(4, true, "BBBBB", true)]
    public async Task RemovalOnASliverWaitsForThePayment(int seats, bool client, string mana, bool cast)
    {
        using var game = Table(seats, client, out var bot);
        var them = game.Players[^1];
        var sliver = BecomesTheTargetInAGameTests.Put(game, them, "Diffusion Sliver");
        var bolt = game.Place(game.Alice, "Fatal Push", ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);

        var context = game.Context(game.Alice);
        using var scope = game.Game.EnterScope();
        var action = await bot.ChoosePriorityActionAsync(context);

        if (!cast) Assert.IsType<PriorityAction.PassAction>(action);
        else Assert.Same(bolt, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.Equal(ZoneType.Battlefield, sliver.Zone);
    }
}
