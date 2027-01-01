using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupDamageTogetherInAGameTests
{
    public static TheoryData<bool> Bots => new() { false, true };

    // Worth casting and worth aiming at are one judgement: creatures the damage can't take attract nothing.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ABotAimsWhereTheDamageArrives(bool client)
    {
        foreach (var (card, mana) in new[] { ("Simoon", "RG"), ("Radiating Lightning", "RRRR"), ("Chandra's Fury", "RRRRR"), ("Seismic Wave", "RRR") })
        {
            using var game = Table(4);
            game.SetTurn(game.Alice);
            var spell = game.Place(game.Alice, card, ZoneType.Hand);
            for (var i = 0; i < 3; i++) game.Place(game.Bob, "Crimson Acolyte");
            var open = Creature(game, game.Carol, "Open", toughness: 1);
            var open2 = Creature(game, game.Carol, "Open Too", toughness: 1);
            game.AddMana(game.Alice, mana);
            Seat(game, client);
            await game.ResolveAsync().WaitAsync(HangGuard.Bound);
            Assert.True(spell.Zone == ZoneType.Graveyard, card + " is not cast");
            Assert.True((open.Zone, open2.Zone) == (ZoneType.Graveyard, ZoneType.Graveyard), card + " is aimed at creatures it cannot hurt");
        }
    }

    // The four damage that finishes a planeswalker counts beside the one for each creature.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ABotFinishesAPlaneswalkerWithChandrasFury(bool client)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Chandra's Fury", ZoneType.Hand);
        var walker = Fixture(game, game.Carol, CardDefinition.Planeswalker("Walker", "{4}", 4));
        if (walker.Counters.Count(CounterType.Loyalty) == 0) walker.Counters.Add(CounterType.Loyalty, 4);
        Creature(game, game.Carol, "Small", toughness: 1);
        game.AddMana(game.Alice, "RRRRR");
        Seat(game, client);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);
        Assert.Equal(ZoneType.Graveyard, walker.Zone);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ABotNeverAimsAtItselfWhenNoOpponentIsLegal(bool client)
    {
        foreach (var (card, mana) in new[] { ("Radiating Lightning", "RRRR"), ("Chandra's Fury", "RRRRR") })
        {
            using var game = Table(2);
            game.SetTurn(game.Alice);
            var spell = game.Place(game.Alice, card, ZoneType.Hand);
            game.Place(game.Bob, "Leyline of Sanctity");
            Creature(game, game.Bob, "Small", toughness: 1);
            game.AddMana(game.Alice, mana);
            Seat(game, client);
            await game.ResolveAsync().WaitAsync(HangGuard.Bound);
            Assert.Equal(20, game.Alice.LifeTotal);
            Assert.Equal(ZoneType.Hand, spell.Zone);
        }
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ABotKeepsItsOwnBetterBoardAndItsLastLife(bool client)
    {
        foreach (var (card, mana) in new[]
        {
            ("Kaervek's Hex", "BBBB"), ("Tropical Storm", "GGGG"), ("Radiant Flames", "RRR"), ("Structural Assault", "RRRRR"), ("Hail Storm", "GGG"),
        })
        {
            using var game = Table(2);
            var storm = card == "Hail Storm";
            game.SetTurn(storm ? game.Bob : game.Alice, storm ? Majik.Core.StateMachine.StepStateType.DeclareAttackers : Majik.Core.StateMachine.StepStateType.PreCombatMain);
            var spell = game.Place(game.Alice, card, ZoneType.Hand);
            foreach (var name in new[] { "Own", "Own Two", "Own Three" })
                Creature(game, game.Alice, name, "{1}{G}", toughness: 1, keywords: "Flying");
            var theirs = Creature(game, game.Bob, "Theirs", "{1}{G}", toughness: 1, keywords: "Flying");
            if (card == "Structural Assault")
            {
                for (var i = 0; i < 3; i++) Fixture(game, game.Alice, CardDefinition.Land("Artifact Land " + i).WithType(CardType.Artifact));
                Fixture(game, game.Bob, CardDefinition.Artifact("Kept", "").WithKeyword("Indestructible"));
            }
            if (storm) game.Alice.LoseLife(19);
            game.AddMana(game.Alice, mana);
            Seat(game, client);
            if (storm) game.Game.BeginCombat(game.Bob).DeclareAttackers([new(theirs, game.Alice)]);
            await game.ResolveAsync().WaitAsync(HangGuard.Bound);
            Assert.True(spell.Zone == ZoneType.Hand, card + " is cast at the bot's own board");
        }
    }

    // Both bots at four seats aim Brigid at whoever fights, and spend a counted hit where it kills.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ABotSpendsACountedHitOnACreatureItTakes(bool client)
    {
        foreach (var (card, mana) in new[] { ("Corpse Lunge", "BBB"), ("Slash of Light", "WW"), ("Hobbit's Sting", "WW") })
            foreach (var takes in new[] { true, false })
            {
                using var game = Table(4);
                game.SetTurn(game.Alice);
                var spell = game.Place(game.Alice, card, ZoneType.Hand);
                game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
                if (card is "Slash of Light" or "Hobbit's Sting") foreach (var name in new[] { "One", "Two" }) Creature(game, game.Alice, name);
                var foe = Creature(game, game.Carol, "Foe", "{2}{G}", toughness: takes ? 2 : 9);
                game.AddMana(game.Alice, mana);
                Seat(game, client);
                await game.ResolveAsync().WaitAsync(HangGuard.Bound);
                if (takes) Assert.True(foe.Zone == ZoneType.Graveyard, card + " is not spent on what it takes: " + spell.Zone);
                else Assert.True(spell.Zone == ZoneType.Hand, card + " is wasted");
                Assert.Equal(20, game.Alice.LifeTotal);
            }
    }

    // A look at a full board weighs each group once for the numbers that change something, not once for each X or payment.
    [Theory]
    [InlineData("Radiant Flames", 250_000)]
    [InlineData("Tropical Storm", 1_000_000)]
    public void ALookAtAHundredCreaturesStaysCheap(string name, int most)
    {
        using var game = Table(2);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, name, ZoneType.Hand);
        foreach (var land in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest" })
            for (var i = 0; i < 2; i++) game.Place(game.Alice, land);
        for (var i = 0; i < 50; i++)
            foreach (var seat in game.Players) Creature(game, seat, "C" + i, "{U}", 9, "Flying");
        var agent = new Majik.Core.Players.Agents.HeuristicBotAgent();
        var context = game.Context();
        using var scope = game.Game.EnterScope();
        AllocationMeasurement.MeasureBytes(() => { _ = agent.ChoosePriorityActionAsync(context).GetAwaiter().GetResult(); }).AtMost(most);
    }

    // Simoon is no use against an opponent who can't be targeted, whatever they have.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ABotHoldsSimoonWhenTheOneItWouldHurtIsNoTarget(bool client)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "Simoon", ZoneType.Hand);
        game.Place(game.Carol, "Leyline of Sanctity");
        foreach (var name in new[] { "First", "Second" }) Creature(game, game.Carol, name, toughness: 1);
        Creature(game, game.Bob, "Large", toughness: 5);
        game.AddMana(game.Alice, "RG");
        Seat(game, client);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);
        Assert.Equal(ZoneType.Hand, spell.Zone);
    }
}
