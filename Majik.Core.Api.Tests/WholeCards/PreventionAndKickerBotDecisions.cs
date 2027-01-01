using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>One position a decision, for both bots at two and four seats.</summary>
[Trait("NotAGuard", "plays single decisions of the bots with the released cards")]
public sealed class PreventionAndKickerBotDecisions
{
    private static readonly string[] Library = [.. Enumerable.Repeat("Swamp", 20)];

    [Theory]
    // Urborg, Yavimaya and Vesuva make mana in play with no mana ability in hand; Eye of Ugin makes none.
    [InlineData(1, "Urborg, Tomb of Yawgmoth", "Forest", 20, "Urborg, Tomb of Yawgmoth")]
    [InlineData(1, "Yavimaya, Cradle of Growth", "Forest", 20, "Yavimaya, Cradle of Growth")]
    [InlineData(1, "Vesuva", "Forest", 20, "Vesuva")]
    [InlineData(0, "Vesuva", "Forest", 20, "Forest")]
    [InlineData(1, "Eye of Ugin", "Forest", 20, "Forest")]
    [InlineData(3, "Maze of Ith", "Forest", 20, "Forest")]
    [InlineData(3, "Maze of Ith", "Polluted Delta", 20, "Polluted Delta")]
    [InlineData(0, "Maze of Ith", null, 20, "Maze of Ith")]
    // With lands enough, or an attack on the board that kills, the maze is the better drop.
    [InlineData(10, "Forest", "Maze of Ith", 20, "Maze of Ith")]
    [InlineData(2, "Forest", "Maze of Ith", 3, "Maze of Ith")]
    public Task TheLandDropGoesWhereItIsNeeded(int lands, string first, string? second, int life, string expected) =>
        ForEachBot(async (game, bot) =>
        {
            Put(game, game.Alice, "Forest", lands);
            game.Place(game.Alice, first, ZoneType.Hand);
            if (second is not null) game.Place(game.Alice, second, ZoneType.Hand);
            Put(game, game.Players[^1], "Colossal Dreadmaw");
            game.Alice.SetLifeTotal(life);
            game.SetTurn(game.Alice);

            var action = Assert.IsType<PriorityAction.PlayLand>(await bot().ChoosePriorityActionAsync(game.Context(game.Alice)));

            Assert.Equal(expected, action.Land.Name);
        });

    [Theory]
    [InlineData("Maze of Ith")]
    [InlineData("Kor Haven")]
    [InlineData("Ith, High Arcanist")]
    public Task OneShieldIsSpentOnOneAttacker(string shield) => ForEachBot(async (game, bot) =>
    {
        Put(game, game.Alice, "Plains", 4);
        Put(game, game.Alice, shield);
        Put(game, game.Alice, "Maze of Ith");
        // Vigilance: the creature is untapped, so only the prevention is worth anything.
        var attacker = Put(game, game.Players[^1], "Serra Angel");
        Attack(game, game.Alice, attacker);

        var done = await Play(game, bot());

        Assert.Equal([attacker], done.Targets);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAttackOnAnotherPlayerIsLetThrough(bool desktop)
    {
        using var game = Table.New(deck: Library, atLeast: 4);
        Put(game, game.Alice, "Maze of Ith");
        Attack(game, game.Players[2], Put(game, game.Players[^1], "Colossal Dreadmaw"));

        Assert.Empty((await Play(game, Agent(game, desktop))).Log);
    }

    [Theory]
    [InlineData("Ornithopter", "Grizzly Bears", false)]
    [InlineData("Ornithopter", "Colossal Dreadmaw", true)]
    [InlineData("Serra Angel", "Grizzly Bears", false)]
    public Task ACreatureIsSacrificedForAKickerOnlyWhenThePlainSpellFallsShort(string fodder, string prey, bool kicked) =>
        ForEachBot(async (game, bot) =>
        {
            Put(game, game.Alice, "Swamp", 2);
            var given = Put(game, game.Alice, fodder);
            var target = Put(game, game.Players[^1], prey);
            game.Place(game.Alice, "Final Flourish", ZoneType.Hand);
            game.SetTurn(game.Alice);

            var done = await Play(game, bot());

            Assert.Equal([kicked ? "cast Final Flourish kicked" : "cast Final Flourish"], done.Log);
            Assert.Equal(ZoneType.Graveyard, target.Zone);
            Assert.Equal(kicked ? ZoneType.Graveyard : ZoneType.Battlefield, given.Zone);
        });

    [Theory]
    [InlineData(5, true)]
    [InlineData(20, false)]
    public Task ALandIsSacrificedForAKickerOnlyToStayAlive(int life, bool kicked) => ForEachBot(async (game, bot) =>
    {
        Put(game, game.Alice, "Forest", 3);
        game.Place(game.Alice, "Falling Timber", ZoneType.Hand);
        game.Alice.SetLifeTotal(life);
        Attack(game, game.Alice, Put(game, game.Players[^1], "Colossal Dreadmaw"), Put(game, game.Players[^1], "Colossal Dreadmaw"));

        Assert.Equal([kicked ? "cast Falling Timber kicked" : "cast Falling Timber"], (await Play(game, bot())).Log);
    });

    [Fact]
    public Task TwoLandsAreNotSacrificedForOneMoreDiscard() => ForEachBot(async (game, bot) =>
    {
        Put(game, game.Alice, "Swamp", 5);
        game.Place(game.Alice, "Bog Down", ZoneType.Hand);
        foreach (var other in game.Players.Skip(1))
            for (var i = 0; i < 5; i++) game.Place(other, "Hill Giant", ZoneType.Hand);
        game.SetTurn(game.Alice);

        Assert.Equal(["cast Bog Down"], (await Play(game, bot())).Log);
    });

    [Fact]
    public Task AShieldThatSavesACreatureIsCastAndNotCycled() => ForEachBot(async (game, bot) =>
    {
        Put(game, game.Alice, "Plains", 3);
        game.Place(game.Alice, "Djeru's Resolve", ZoneType.Hand);
        var blocker = Put(game, game.Alice, "Serra Angel");
        var attacker = Put(game, game.Players[^1], "Colossal Dreadmaw");
        game.SetTurn(game.Players[^1], StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Players[^1], game.Alice, attacker);
        LiveAttack.Block(blocker, attacker);

        var done = await Play(game, bot());

        Assert.Equal(["cast Djeru's Resolve"], done.Log);
        Assert.Equal([blocker], done.Targets);
    });

    // The untap of one creature has its own worth: the shield is not held until there is damage to stop.
    [Fact]
    public Task AnUntapShieldUntapsABlocker() => ForEachBot(async (game, bot) =>
    {
        Put(game, game.Alice, "Plains", 3);
        game.Place(game.Alice, "Djeru's Resolve", ZoneType.Hand);
        var blocker = Put(game, game.Alice, "Serra Angel");
        blocker.Tap();
        var attacker = Put(game, game.Players[^1], "Colossal Dreadmaw");
        game.SetTurn(game.Players[^1], StepStateType.DeclareAttackers);
        LiveAttack.Declare(game.Players[^1], game.Alice, attacker);

        var done = await Play(game, bot());

        Assert.Equal(["cast Djeru's Resolve"], done.Log);
        Assert.Equal([blocker], done.Targets);
    });

    [Theory]
    [InlineData("Mask of Immolation", 1, true)]
    [InlineData("Mask of Immolation", 20, false)]
    [InlineData("Mortarpod", 1, true)]
    [InlineData("Mortarpod", 20, false)]
    public Task TheEquippedCreatureIsSacrificedForTheLastPointOfLife(string equipment, int life, bool given) =>
        ForEachBot(async (game, bot) =>
        {
            var foe = game.Players[^1];
            Put(game, game.Alice, "Mountain", 3);
            var bearer = Put(game, game.Alice, "Grizzly Bears");
            Put(game, game.Alice, "Hill Giant");
            Put(game, game.Alice, equipment).AttachTo(bearer);
            foe.SetLifeTotal(life);
            game.SetTurn(game.Alice);

            var done = await Play(game, bot());

            if (!given) Assert.Equal(ZoneType.Battlefield, bearer.Zone);
            else Assert.Same(foe, done.Targets[0]);
            Assert.Equal(given, foe.LifeTotal <= 0);
        });

    // Only an ability with no mana to pay is offered to the engine's bot on lands alone, so these three are the client's.
    [Theory]
    [InlineData("Capashen Standard", 2)]
    [InlineData("Capashen Standard", 4)]
    [InlineData("Illuminated Wings", 2)]
    [InlineData("Illuminated Wings", 4)]
    [InlineData("Inferno Fist", 2)]
    [InlineData("Inferno Fist", 4)]
    public Task AnAuraIsCashedInWhenItsHostIsDying(string aura, int seats) => CashIn(aura, seats, desktop: true, dying: true);

    [Theory]
    [InlineData("Capashen Standard")]
    [InlineData("Illuminated Wings")]
    [InlineData("Inferno Fist")]
    [InlineData("Fire Whip")]
    public async Task AnAuraIsKeptWhileItsHostLives(string aura)
    {
        foreach (var seats in (int[])[2, 4])
            foreach (var desktop in (bool[])[false, true])
                await CashIn(aura, seats, desktop, dying: false);
    }

    /// <summary>Rule 702.6a: what an Equipment stops its bearer from doing is weighed against the ability it gives.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HeavyArbalestIsCarried(int seats)
    {
        using var game = Table.New(deck: Library, atLeast: seats);
        Put(game, game.Alice, "Forest", 7);
        Put(game, game.Alice, "Heavy Arbalest");
        var bearer = Put(game, game.Alice, "Serra Angel");
        var victim = Put(game, game.Players[^1], "Llanowar Elves");
        game.SetTurn(game.Alice);

        var done = await Play(game, Agent(game, desktop: true));

        Assert.Equal([bearer, victim], done.Targets);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    private static async Task CashIn(string aura, int seats, bool desktop, bool dying)
    {
        using var game = Table.New(deck: Library, atLeast: seats);
        var foe = game.Players[^1];
        Put(game, game.Alice, "Mystic Monastery", 6);
        var host = Put(game, game.Alice, "Grizzly Bears");
        var attached = Put(game, game.Alice, aura);
        attached.AttachTo(host);
        game.SetTurn(foe);
        if (dying)
        {
            game.AddMana(foe, "1BB");
            Assert.True(await game.CastAsync(foe, game.Place(foe, "Murder", ZoneType.Hand), host));
        }

        var done = await Play(game, Agent(game, desktop));

        Assert.Equal(dying, done.Log.Contains($"use {aura}"));
        Assert.Equal(dying ? ZoneType.Graveyard : ZoneType.Battlefield, attached.Zone);
    }

    [Theory]
    [InlineData("Wolfwillow Haven", 3)]
    [InlineData("Unbridled Growth", 1)]
    public Task AnAuraThatFeedsALandIsKeptWhileLandsAreFew(string aura, int lands) => ForEachBot(async (game, bot) =>
    {
        Put(game, game.Alice, "Forest", lands);
        var land = Put(game, game.Alice, "Forest");
        var attached = Put(game, game.Alice, aura);
        attached.AttachTo(land);
        game.AddMana(game.Alice, "4G");
        game.SetTurn(game.Alice);

        await Play(game, bot());

        Assert.Same(land, attached.AttachedTo);
    });

    private static async Task ForEachBot(Func<TestGame, Func<IPlayerAgent>, Task> play)
    {
        foreach (var seats in (int[])[2, 4])
            foreach (var desktop in (bool[])[false, true])
            {
                using var game = Table.New(deck: Library, atLeast: seats);
                await play(game, () => Agent(game, desktop));
            }
    }

    private sealed record Decisions(IReadOnlyList<string> Log, IReadOnlyList<object> Targets);

    private static async Task<Decisions> Play(TestGame game, IPlayerAgent bot)
    {
        List<string> log = [];
        List<object> targets = [];
        game.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
        {
            if (cast.Spell.Controller != game.Alice) return;
            log.Add($"cast {cast.Spell.Card.Name}{(cast.Spell is Majik.Core.Spells.Spell { WasKicked: true } ? " kicked" : "")}");
            targets.AddRange(OntoTheStack.TargetsOf((IStackObject)cast.Spell));
        });
        game.Services.EventBus.Subscribe<AbilityActivatedEvent>(used =>
        {
            if (used.Ability is IManaAbility || used.Ability.Controller != game.Alice) return;
            log.Add($"use {((ICard)used.Ability.Source!).Name}");
            targets.AddRange(OntoTheStack.TargetsOf(used.Ability));
        });
        game.SetAgent(game.Alice, bot);
        await game.ResolveAsync();
        return new(log, targets);
    }

    private static void Attack(TestGame game, Player defender, params Permanent[] attackers)
    {
        var foe = game.Players[^1];
        game.SetTurn(foe, StepStateType.DeclareBlockers);
        LiveAttack.Declare(foe, defender, attackers);
        LiveAttack.NoBlocks(foe);
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static void Put(TestGame game, Player player, string name, int count)
    {
        for (var i = 0; i < count; i++) Put(game, player, name);
    }

    private static IPlayerAgent Agent(TestGame game, bool desktop) => desktop
        ? new BotPlayerAgent(game.Alice, new BotConfig("Release", RandomSeed: 7550, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
