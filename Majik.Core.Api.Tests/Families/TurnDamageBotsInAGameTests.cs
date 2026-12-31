using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.Api.Tests.WholeCards;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("what both bots protect, whom they name and what they pay for it")]
public sealed class TurnDamageBotsInAGameTests(ITestOutputHelper output)
{
    private sealed record Table(TestGame Game, Player You, Player Foe, IPlayerAgent Bot);

    private static Table New(bool client)
    {
        var game = EnteredThisTurnInAGameTests.NewGame(4);
        var you = game.Alice;
        var bot = client ? (IPlayerAgent)BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        return new(game, you, game.Players[^1], bot);
    }

    private static Permanent[] Put(TestGame game, Player player, params string[] names) =>
        [.. names.Select(name => { var p = (Permanent)game.Place(player, name); p.ClearSummoningSickness(); return p; })];

    /// <summary>One priority round. The bot acts as it does in a game; everybody else passes.</summary>
    private async Task<List<string>> Act(Table t)
    {
        var done = new List<string>();
        t.Game.Services.EventBus.Subscribe<SpellCastEvent>(e => done.Add(Say(e.Spell.Card.Name, e.Spell)));
        t.Game.Services.EventBus.Subscribe<AbilityActivatedEvent>(e =>
        {
            if (e.Ability is not IManaAbility) done.Add(Say(((ICard)e.Ability.Source!).Name, (IStackObject)e.Ability));
        });
        await t.Game.ResolveAsync();
        output.WriteLine($"{t.Bot.GetType().Name}: {string.Join(" | ", done)}");
        return done;

        static string Say(string name, IStackObject item) =>
            $"{name}>{string.Join("+", OntoTheStack.TargetsOf(item).OfType<ICard>().Select(c => $"{c.Name}/{c.Controller!.Name}"))}";
    }

    private static void Attack(Table t, Permanent[] attackers, params (Permanent Blocker, Permanent Attacker)[] blocks)
    {
        t.Game.SetTurn(t.Foe, StepStateType.DeclareAttackers);
        LiveAttack.Declare(t.Foe, t.You, attackers);
        LiveAttack.NoBlocks(t.Foe);
        foreach (var (blocker, attacker) in blocks) LiveAttack.Block(blocker, attacker);
        t.Game.SetTurn(t.Foe, StepStateType.DeclareBlockers);
    }

    [Theory]
    [InlineData(false, "Safeguard", "6WWW", "Hill Giant", "Rumbling Baloth")]
    [InlineData(true, "Safeguard", "6WWW", "Hill Giant", "Rumbling Baloth")]
    [InlineData(false, "Songstitcher", "3WWW", "Wind Drake", "Serra Angel")]
    [InlineData(true, "Songstitcher", "3WWW", "Wind Drake", "Serra Angel")]
    public async Task EachLethalAttackerIsStopped(bool client, string shield, string mana, string a, string b)
    {
        var t = New(client);
        using var game = t.Game;
        Put(game, t.You, shield);
        t.You.LifeTotal = 2;
        game.AddMana(t.You, mana);
        Attack(t, Put(game, t.Foe, a, b));
        var done = await Act(t);
        Assert.Equal(2, done.Distinct().Count());
        Assert.Equal(2, done.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CloudChariotSavesBothBlockers(bool client)
    {
        var t = New(client);
        using var game = t.Game;
        Put(game, t.You, "Soratami Cloud Chariot");
        var mine = Put(game, t.You, "Serra Angel", "Shivan Dragon");
        var theirs = Put(game, t.Foe, "Colossal Dreadmaw", "Colossal Dreadmaw");
        game.AddMana(t.You, "8");
        Attack(t, theirs, (mine[0], theirs[0]), (mine[1], theirs[1]));
        Assert.Equal(["Soratami Cloud Chariot>Serra Angel/Alice", "Soratami Cloud Chariot>Shivan Dragon/Alice"], (await Act(t)).Order());
    }

    [Theory]
    [InlineData(false, "Urborg Phantom", "UUUUU")]
    [InlineData(true, "Urborg Phantom", "UUUUU")]
    [InlineData(false, "Moonlight Geist", "9WWW")]
    [InlineData(true, "Moonlight Geist", "9WWW")]
    [InlineData(false, "Radiant Kavu", "RRRGGGWWW")]
    [InlineData(true, "Radiant Kavu", "RRRGGGWWW")]
    public async Task OneActivationForOneHit(bool client, string name, string mana)
    {
        var t = New(client);
        using var game = t.Game;
        var mine = Put(game, t.You, name);
        var theirs = Put(game, t.Foe, "Air Elemental");
        game.AddMana(t.You, mana);
        game.SetTurn(t.You, StepStateType.DeclareAttackers);
        LiveAttack.Declare(t.You, t.Foe, mine);
        LiveAttack.Block(theirs[0], mine[0]);
        game.SetTurn(t.You, StepStateType.DeclareBlockers);
        var done = await Act(t);
        // The engine's own bot activates nothing in its own combat.
        Assert.Equal(client ? [name + ">"] : [], done);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SereneSunsetNamesTheAttackersOnly(bool client)
    {
        var t = New(client);
        using var game = t.Game;
        Put(game, t.You, "Grizzly Bears", "Grizzly Bears");
        Put(game, t.Foe, "Llanowar Elves");
        for (var i = 0; i < 9; i++) game.Place(t.You, "Forest");
        game.Place(t.You, "Serene Sunset", ZoneType.Hand);
        t.You.LifeTotal = 4;
        Attack(t, Put(game, t.Foe, "Hill Giant", "Rumbling Baloth"));
        Assert.Equal(["Serene Sunset>Rumbling Baloth/Dave+Hill Giant/Dave"], await Act(t));
    }

    [Theory]
    [InlineData(false, "Soul Parry", "Plains")]
    [InlineData(true, "Soul Parry", "Plains")]
    [InlineData(false, "Redeem", "Plains")]
    [InlineData(true, "Redeem", "Plains")]
    [InlineData(false, "Azorius Ploy", "Tundra")]
    [InlineData(true, "Azorius Ploy", "Tundra")]
    public async Task OneTargetWhenOneIsWorthIt(bool client, string name, string land)
    {
        var t = New(client);
        using var game = t.Game;
        var mine = Put(game, t.You, "Serra Angel", "Grizzly Bears");
        Put(game, t.Foe, "Llanowar Elves");
        for (var i = 0; i < 5; i++) game.Place(t.You, land);
        game.Place(t.You, name, ZoneType.Hand);
        var theirs = Put(game, t.Foe, "Colossal Dreadmaw");
        game.SetTurn(t.You, StepStateType.PreCombatMain);
        Assert.Empty(await Act(t));
        Attack(t, theirs, (mine[0], theirs[0]));
        Assert.Equal([$"{name}>" + name switch
        {
            "Soul Parry" => "Colossal Dreadmaw/Dave",
            "Redeem" => "Serra Angel/Alice",
            _ => "Colossal Dreadmaw/Dave+Serra Angel/Alice",
        }], await Act(t));
    }

    [Theory]
    [InlineData("Trained Pronghorn", 0, 20)]
    [InlineData("Burrenton Forge-Tender", 0, 20)]
    [InlineData("Burrenton Forge-Tender", 0, 3)]
    [InlineData("Auriok Replica", 1, 20)]
    [InlineData("Auriok Replica", 1, 3)]
    [InlineData("Resistance Fighter", 0, 20)]
    [InlineData("Resistance Fighter", 0, 3)]
    [InlineData("Prahv, Spires of Order", 6, 20)]
    [InlineData("Prahv, Spires of Order", 6, 3)]
    [InlineData("Scarecrow", 6, 20)]
    [InlineData("Scarecrow", 6, 3)]
    public async Task ThePriceIsWeighed(string name, int lands, int life)
    {
        foreach (var client in new[] { false, true })
        {
            var t = New(client);
            using var game = t.Game;
            var mine = Put(game, t.You, name);
            for (var i = 0; i < lands; i++) game.Place(t.You, "Tundra");
            game.Place(t.You, "Serra Angel", ZoneType.Hand);
            t.You.LifeTotal = life;
            var theirs = Put(game, t.Foe, name == "Scarecrow" ? "Wind Drake" : "Hill Giant", "Llanowar Elves");
            if (name == "Scarecrow") t.You.LifeTotal = life == 3 ? 2 : life;
            Attack(t, theirs[..1], name == "Trained Pronghorn" ? [(mine[0], theirs[0])] : []);
            var done = await Act(t);
            if (life == 3) Assert.StartsWith(name, Assert.Single(done));
            else Assert.Empty(done);
        }
    }

    [Theory]
    [InlineData("Forfend", "Pyroclasm", "1R")]
    [InlineData("Safe Passage", "Pyroclasm", "1R")]
    [InlineData("Safe Passage", "Volcanic Fallout", "1RR")]
    [InlineData("Luminesce", "Pyroclasm", "1R")]
    [InlineData("Forfend", "Lightning Bolt", "R")]
    [InlineData("Endure", "Lava Spike", "R")]
    public async Task ASweepOnTheStackIsAnswered(string name, string sweep, string mana)
    {
        foreach (var client in new[] { false, true })
        {
            var t = New(client);
            using var game = t.Game;
            var mine = Put(game, t.You, "Grizzly Bears", "Grizzly Bears", "Grizzly Bears");
            for (var i = 0; i < 5; i++) game.Place(t.You, "Plains");
            game.Place(t.You, name, ZoneType.Hand);
            game.SetTurn(t.Foe, StepStateType.PreCombatMain);
            game.AddMana(t.Foe, mana);
            if (sweep == "Lava Spike") t.You.LifeTotal = 3;
            var card = game.Place(t.Foe, sweep, ZoneType.Hand);
            Assert.True(await (sweep is "Lightning Bolt" ? game.CastAsync(t.Foe, card, mine[0])
                : sweep is "Lava Spike" ? game.CastAsync(t.Foe, card, t.You) : game.CastAsync(t.Foe, card)));
            Assert.Equal([name + ">"], await Act(t));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoSmallAttackersThatKillTogetherAreBothStopped(bool client)
    {
        var t = New(client);
        using var game = t.Game;
        Put(game, t.You, "Safeguard");
        for (var i = 0; i < 6; i++) game.Place(t.You, "Plains");
        t.You.LifeTotal = 2;
        Attack(t, Put(game, t.Foe, "Grizzly Bears", "Grizzly Bears"));
        Assert.Equal(2, (await Act(t)).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIdleConstellationTriggerNamesAnOwnCreature(bool client)
    {
        var t = New(client);
        using var game = t.Game;
        var dragon = Put(game, t.Foe, "Shivan Dragon")[0];
        var angel = Put(game, t.You, "Serra Angel")[0];
        game.SetTurn(t.You);
        game.AddMana(t.You, "2W");
        game.Place(t.You, "Harvestguard Alseids", ZoneType.Hand);
        Assert.Single(await Act(t));
        using var scope = game.Game.EnterScope();
        Assert.Equal(0, DamageFunnel.Deal(angel, 1, dragon));
        Assert.Equal(1, DamageFunnel.Deal(dragon, 1, angel));
    }
}
