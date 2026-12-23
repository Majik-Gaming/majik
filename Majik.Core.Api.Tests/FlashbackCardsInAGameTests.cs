using FluentAssertions;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 702.34a: every card whose flashback definition is generated, played for its printed cost from the hand and for its
/// flashback cost from the graveyard, at two and four seats. Each printed clause of each card is asserted.
/// </summary>
public sealed class FlashbackCardsInAGameTests
{
    /// <summary>Arranges a game, queues the choices of the cast and returns the checks run after it resolved.</summary>
    private delegate Action Play(TestGame game, Player you, Player foe);

    private sealed record Card1(string Hand, string Flashback, Play Play, int? X = null);

    private static readonly Dictionary<string, Card1> Cards = new()
    {
        ["Abandon the Post"] = new("{1}{R}", "{3}{R}", CantBlockTwo),
        ["Nightbird's Clutches"] = new("{1}{R}", "{3}{R}", CantBlockTwo),
        ["Ancient Grudge"] = new("{1}{R}", "{G}", (g, you, foe) => Destroy(g, you, foe, "Sol Ring")),
        ["Ray of Revelation"] = new("{1}{W}", "{G}", (g, you, foe) => Destroy(g, you, foe, "Glorious Anthem")),
        ["Strangling Soot"] = new("{2}{B}", "{5}{R}", (g, you, foe) =>
        {
            var big = g.Place(foe, "Craw Wurm");
            var check = Destroy(g, you, foe, "Grizzly Bears");
            return () =>
            {
                check();
                big.Zone.Should().Be(ZoneType.Battlefield, "toughness 4 is not a target");
            };
        }),
        ["Artful Dodge"] = new("{U}", "{U}", (g, you, foe) =>
        {
            var attacker = (Permanent)g.Place(you, "Grizzly Bears");
            var blocker = (Permanent)g.Place(foe, "Hill Giant");
            g.Script(you).QueueTargets([attacker]);
            return () => BlockLegality.CanBlock((Creature)blocker, (Creature)attacker, out _).Should().BeFalse();
        }),
        ["Crippling Fatigue"] = new("{1}{B}{B}", "{1}{B}", (g, you, foe) =>
        {
            var target = (Creature)g.Place(foe, "Craw Wurm");
            g.Script(you).QueueTargets([target]);
            var life = you.LifeTotal;
            var fromGraveyard = () => you.Zones.Exile.GetCards().Any(c => c.Name == "Crippling Fatigue");
            return () =>
            {
                (target.Power, target.Toughness).Should().Be((4, 2));
                you.LifeTotal.Should().Be(life - (fromGraveyard() ? 3 : 0));
            };
        }),
        ["Deep Reconnaissance"] = new("{2}{G}", "{4}{G}", (g, you, foe) =>
        {
            var land = g.Place(you, "Forest", ZoneType.Library);
            var other = g.Place(you, "Grizzly Bears", ZoneType.Library);
            g.Script(you).QueueChoice(options => options.Where(o => ReferenceEquals(o, land)).ToList());
            return () =>
            {
                land.Zone.Should().Be(ZoneType.Battlefield);
                ((Permanent)land).IsTapped.Should().BeTrue();
                other.Zone.Should().Be(ZoneType.Library);
            };
        }),
        ["Devil's Play"] = new("{X}{R}", "{X}{R}{R}{R}", (g, you, foe) =>
        {
            g.Script(you).QueueTargets([foe]);
            var life = foe.LifeTotal;
            return () => foe.LifeTotal.Should().Be(life - 3);
        }, X: 3),
        ["Firebolt"] = new("{R}", "{4}{R}", (g, you, foe) => Damage(g, you, foe, 2)),
        ["Geistflame"] = new("{R}", "{3}{R}", (g, you, foe) => Damage(g, you, foe, 1)),
        ["Fires of Undeath"] = new("{2}{R}", "{5}{B}", (g, you, foe) => Damage(g, you, foe, 2)),
        ["Tome Blast"] = new("{1}{R}", "{4}{R}", (g, you, foe) => Damage(g, you, foe, 2)),
        ["Dread Return"] = new("{2}{B}{B}", "", (g, you, foe) => Reanimate(g, you, "Craw Wurm")),
        ["Unburial Rites"] = new("{4}{B}", "{3}{W}", (g, you, foe) => Reanimate(g, you, "Craw Wurm")),
        ["Dryad's Revival"] = new("{2}{G}", "{4}{G}", (g, you, foe) => ReturnToHand(g, you, "Forest")),
        ["Morgue Theft"] = new("{1}{B}", "{4}{B}", (g, you, foe) => ReturnToHand(g, you, "Craw Wurm")),
        ["Mystic Retrieval"] = new("{3}{U}", "{2}{R}", (g, you, foe) => ReturnToHand(g, you, "Lightning Bolt")),
        ["Duel Tactics"] = new("{R}", "{1}{R}", (g, you, foe) =>
        {
            var target = (Creature)g.Place(foe, "Craw Wurm");
            var attacker = (Creature)g.Place(you, "Grizzly Bears");
            g.Script(you).QueueTargets([target]);
            return () =>
            {
                target.Damage.Should().Be(1);
                BlockLegality.CanBlock(target, attacker, out _).Should().BeFalse("it can't block this turn");
            };
        }),
        ["Howling Gale"] = new("{1}{G}", "{1}{G}", (g, you, foe) =>
        {
            var flyer = (Creature)g.Place(foe, "Serra Angel");
            var mine = (Creature)g.Place(you, "Wind Drake");
            var ground = (Creature)g.Place(foe, "Grizzly Bears");
            var lives = g.Players.ToDictionary(p => p, p => p.LifeTotal);
            return () =>
            {
                flyer.Damage.Should().Be(1);
                mine.Damage.Should().Be(1);
                ground.Damage.Should().Be(0);
                foreach (var player in g.Players) player.LifeTotal.Should().Be(lives[player] - 1);
            };
        }),
        ["Volcanic Spray"] = new("{1}{R}", "{1}{R}", (g, you, foe) =>
        {
            var flyer = (Creature)g.Place(foe, "Serra Angel");
            var mine = (Creature)g.Place(you, "Craw Wurm");
            var ground = (Creature)g.Place(foe, "Craw Wurm");
            var lives = g.Players.ToDictionary(p => p, p => p.LifeTotal);
            return () =>
            {
                flyer.Damage.Should().Be(0);
                mine.Damage.Should().Be(1);
                ground.Damage.Should().Be(1);
                foreach (var player in g.Players) player.LifeTotal.Should().Be(lives[player] - 1);
            };
        }),
        ["Rolling Temblor"] = new("{2}{R}", "{4}{R}{R}", (g, you, foe) =>
        {
            var flyer = (Creature)g.Place(foe, "Serra Angel");
            var mine = (Creature)g.Place(you, "Craw Wurm");
            var ground = (Creature)g.Place(foe, "Craw Wurm");
            var life = foe.LifeTotal;
            return () =>
            {
                flyer.Damage.Should().Be(0);
                mine.Damage.Should().Be(2);
                ground.Damage.Should().Be(2);
                foe.LifeTotal.Should().Be(life);
            };
        }),
        ["Rally the Peasants"] = new("{2}{W}", "{2}{R}", (g, you, foe) =>
        {
            var mine = (Creature)g.Place(you, "Grizzly Bears");
            var second = (Creature)g.Place(you, "Hill Giant");
            var theirs = (Creature)g.Place(foe, "Grizzly Bears");
            return () =>
            {
                (mine.Power, mine.Toughness).Should().Be((4, 2));
                (second.Power, second.Toughness).Should().Be((5, 3));
                theirs.Power.Should().Be(2);
            };
        }),
        ["Reckless Charge"] = new("{R}", "{2}{R}", (g, you, foe) => Pump(g, you, 5, 2, "Haste")),
        ["Sylvan Might"] = new("{1}{G}", "{2}{G}{G}", (g, you, foe) => Pump(g, you, 4, 4, "Trample")),
        ["Wild Hunger"] = new("{2}{G}", "{3}{R}", (g, you, foe) => Pump(g, you, 5, 3, "Trample")),
        ["Thrill of the Hunt"] = new("{G}", "{W}", (g, you, foe) => Pump(g, you, 3, 4, null)),
        ["Chill of Foreboding"] = new("{2}{U}", "{7}{U}", (g, you, foe) =>
        {
            foreach (var player in g.Players)
                for (var i = 0; i < 7; i++) g.Place(player, "Island", ZoneType.Library);
            return () =>
            {
                foreach (var player in g.Players) player.Zones.Library.GetCards().Should().HaveCount(2, "each player mills five");
            };
        }),
        ["Dream Twist"] = new("{U}", "{1}{U}", (g, you, foe) =>
        {
            for (var i = 0; i < 5; i++) g.Place(foe, "Island", ZoneType.Library);
            g.Script(you).QueueTargets([foe]);
            return () => foe.Zones.Library.GetCards().Should().HaveCount(2);
        }),
        ["Otherworldly Gaze"] = new("{U}", "{1}{U}", (g, you, foe) =>
        {
            var top = new[] { "Island", "Forest", "Swamp", "Plains" }.Select(n => g.Place(you, n, ZoneType.Library)).ToList();
            g.Script(you).QueueSurveilDecision(new SurveilAction.SurveilDecision([top[0]], [top[2], top[1]]));
            return () =>
            {
                top[0].Zone.Should().Be(ZoneType.Graveyard);
                you.Zones.Library.GetCards().Take(3).Should().Equal(top[2], top[1], top[3]);
            };
        }),
        ["Think Twice"] = new("{1}{U}", "{2}{U}", (g, you, foe) =>
        {
            var drawn = g.Place(you, "Island", ZoneType.Library);
            return () => drawn.Zone.Should().Be(ZoneType.Hand);
        }),
    };

    private static Action CantBlockTwo(TestGame g, Player you, Player foe)
    {
        var attacker = (Creature)g.Place(you, "Grizzly Bears");
        var first = (Creature)g.Place(foe, "Hill Giant");
        var second = (Creature)g.Place(foe, "Craw Wurm");
        var third = (Creature)g.Place(foe, "Grizzly Bears");
        g.Script(you).QueueTargets([first, second]);
        return () =>
        {
            BlockLegality.CanBlock(first, attacker, out _).Should().BeFalse();
            BlockLegality.CanBlock(second, attacker, out _).Should().BeFalse();
            BlockLegality.CanBlock(third, attacker, out _).Should().BeTrue("it was not a target");
        };
    }

    private static Action Destroy(TestGame g, Player you, Player foe, string name)
    {
        var target = g.Place(foe, name);
        g.Script(you).QueueTargets([target]);
        return () => target.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static Action Damage(TestGame g, Player you, Player foe, int amount)
    {
        g.Script(you).QueueTargets([foe]);
        var life = foe.LifeTotal;
        return () => foe.LifeTotal.Should().Be(life - amount);
    }

    private static Action Reanimate(TestGame g, Player you, string name)
    {
        var dead = g.Place(you, name, ZoneType.Graveyard);
        g.Script(you).QueueTargets([dead]);
        return () => dead.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static Action ReturnToHand(TestGame g, Player you, string name)
    {
        var dead = g.Place(you, name, ZoneType.Graveyard);
        g.Script(you).QueueTargets([dead]);
        return () => dead.Zone.Should().Be(ZoneType.Hand);
    }

    private static Action Pump(TestGame g, Player you, int power, int toughness, string? keyword)
    {
        var target = (Creature)g.Place(you, "Grizzly Bears");
        g.Script(you).QueueTargets([target]);
        return () =>
        {
            (target.Power, target.Toughness).Should().Be((power, toughness));
            if (keyword is not null) CombatAbilities.HasKeyword(target, keyword).Should().BeTrue();
        };
    }

    public static TheoryData<string, int, bool> Cases()
    {
        var cases = new TheoryData<string, int, bool>();
        foreach (var name in Cards.Keys)
            foreach (var seats in new[] { 2, 4 })
                foreach (var fromGraveyard in new[] { false, true })
                    cases.Add(name, seats, fromGraveyard);
        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    [Validates("Ancient Grudge", 1)]
    [Validates("Devil's Play", 1)]
    [Validates("Ray of Revelation", 1)]
    [Validates("Think Twice", 1)]
    public async Task EveryPrintedClauseWorks(string name, int seats, bool fromGraveyard)
    {
        var entry = Cards[name];
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var foe = seats == 2 ? game.Bob : game.Carol;
        var card = (Card)game.Place(you, name, fromGraveyard ? ZoneType.Graveyard : ZoneType.Hand);
        var check = entry.Play(game, you, foe);
        if (entry.X is { } x) game.Script(you).QueueX(x);
        var text = fromGraveyard ? entry.Flashback : entry.Hand;
        var cost = ManaCost.Parse(text);
        if (cost.HasX) cost = cost.WithX(entry.X!.Value);
        if (text.Length != 0) game.AddMana(you, cost.ToBraceString());

        if (fromGraveyard && name == "Dread Return")
        {
            var fodder = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(you, "Grizzly Bears")).ToList();
            game.Script(you).QueueChoice(options => fodder.Cast<object>().ToList());
        }

        var action = new PriorityAction.CastSpell(card, [],
            AlternativeCost: fromGraveyard ? new FlashbackAlternativeCost(ManaCost.Parse(text.Length == 0 ? "{0}" : text)) : null);
        (await game.ActAsync(you, action)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("the whole cost was paid");
        await game.ResolveAsync();

        card.Zone.Should().Be(fromGraveyard ? ZoneType.Exile : ZoneType.Graveyard);
        if (fromGraveyard && name == "Dread Return")
            you.Zones.Graveyard.GetCards().Where(c => c.Name == "Grizzly Bears").Should().HaveCount(3);
        check();
    }
}
