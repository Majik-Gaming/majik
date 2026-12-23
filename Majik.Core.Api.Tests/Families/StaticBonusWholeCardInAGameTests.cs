using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.CombatKeywordLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The whole card, not only the line a family reads: each of these cards is cast, and every printed line and every clause
/// of it is seen to do what it says, in a real combat (CR 508, 509, 510), a real targeting check (CR 702.11, 702.18) or
/// on the board, on a creature the line reaches and on one it leaves out.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class StaticBonusWholeCardInAGameTests
{
    /// <summary>A printed card and the games that play its printed lines. The lines are written here as printed, without
    /// reminder text, and are compared with the card's own.</summary>
    private sealed record Whole(string[] Lines, Func<string, Task> Play);

    private static readonly Regex Reminder = new(@"\s*\([^()]*\)", RegexOptions.CultureInvariant);

    private static readonly IReadOnlyDictionary<string, Whole> Cards = new Dictionary<string, Whole>(StringComparer.Ordinal)
    {
        ["Aang, Air Nomad"] = new(["Flying", "Vigilance", "Other creatures you control have vigilance."], async card =>
        {
            await Flies(card);
            await Vigilant(card, In.Self);
            await Vigilant(card, In.Yours("Grizzly Bears"));
            await NotVigilant(card, In.Theirs("Grizzly Bears"));
        }),
        ["Akroma's Devoted"] = new(["Cleric creatures have vigilance."], async card =>
        {
            await Vigilant(card, In.Self);
            await Vigilant(card, In.Yours("Grizzly Bears", CardSubtype.Cleric));
            await Vigilant(card, In.Theirs("Grizzly Bears", CardSubtype.Cleric));
            await NotVigilant(card, In.Yours("Grizzly Bears"));
        }),
        ["Anaba Spirit Crafter"] = new(["Minotaur creatures get +1/+0."], card => Sized(card, (1, 0),
            [In.Self, In.Yours("Hurloon Minotaur"), In.Theirs("Hurloon Minotaur")], [In.Yours("Grizzly Bears")])),
        ["Assault Drone"] = new(["Artifact creatures you control get +1/+0."], card => Sized(card, (1, 0),
            [In.Self, In.Yours("Memnite")], [In.Yours("Grizzly Bears"), In.Theirs("Memnite")])),
        ["Aven Brigadier"] = new(["Flying", "Other Bird creatures get +1/+1.", "Other Soldier creatures get +1/+1."], async card =>
        {
            await Flies(card);
            await Sized(card, (1, 1), [In.Yours("Storm Crow"), In.Theirs("Storm Crow"),
                In.Yours("Grizzly Bears", CardSubtype.Soldier), In.Theirs("Grizzly Bears", CardSubtype.Soldier)],
                [In.Self, In.Yours("Grizzly Bears")]);
            await Sized(card, (2, 2), [In.Yours("Storm Crow", CardSubtype.Soldier)], []);
        }),
        ["Aysen Highway"] = new(["White creatures have plainswalk."], async card =>
        {
            await Walks(card, "Plains", In.Yours("Savannah Lions"));
            await Walks(card, "Plains", In.Theirs("Savannah Lions"));
            await DoesNotWalk(card, "Plains", In.Yours("Grizzly Bears"));
        }),
        ["Command Subadjunct"] = new(["Artifact creatures you control have vigilance."], async card =>
        {
            await Vigilant(card, In.Self);
            await Vigilant(card, In.Yours("Memnite"));
            await NotVigilant(card, In.Yours("Grizzly Bears"));
            await NotVigilant(card, In.Theirs("Memnite"));
        }),
        ["Devil Dinosaur"] = new(["Trample", "Other Dinosaurs you control get +1/+1 and have hexproof."], async card =>
        {
            await Tramples(card, In.Self);
            await Sized(card, (1, 1), [In.Yours("Raptor Companion")],
                [In.Self, In.Theirs("Raptor Companion"), In.Yours("Grizzly Bears")]);
            await Targeted(card, In.Yours("Raptor Companion"), byOpponent: false, byController: true);
            await Targeted(card, In.Theirs("Raptor Companion"), byOpponent: true, byController: true);
            await Targeted(card, In.Yours("Grizzly Bears"), byOpponent: true, byController: true);
            await Targeted(card, In.Self, byOpponent: true, byController: true);
        }),
        ["Dominion Supervisor"] = new(
            ["When this creature enters, put a +1/+1 counter on target creature.", "Creatures you control with counters on them have trample."],
            SupervisorPlays),
        ["Dread of Night"] = new(["White creatures get -1/-1."], async card =>
        {
            await Sized(card, (-1, -1), [In.Yours("Siege Mastodon"), In.Theirs("Siege Mastodon")], [In.Yours("Grizzly Bears")]);
            await Dies(card, "Suntail Hawk");
        }),
        ["Eladamri, Lord of Leaves"] = new(["Other Elf creatures have forestwalk.", "Other Elves have shroud."], async card =>
        {
            await Walks(card, "Forest", In.Yours("Llanowar Elves"));
            await Walks(card, "Forest", In.Theirs("Llanowar Elves"));
            await DoesNotWalk(card, "Forest", In.Self);
            await DoesNotWalk(card, "Forest", In.Yours("Grizzly Bears"));
            await Targeted(card, In.Yours("Llanowar Elves"), byOpponent: false, byController: false);
            await Targeted(card, In.Theirs("Llanowar Elves"), byOpponent: false, byController: false);
            await Targeted(card, In.Self, byOpponent: true, byController: true);
            await Targeted(card, In.Yours("Grizzly Bears"), byOpponent: true, byController: true);
        }),
        ["Flowstone Surge"] = new(["Creatures you control get +1/-1."], async card =>
        {
            await Sized(card, (1, -1), [In.Yours("Grizzly Bears")], [In.Theirs("Grizzly Bears")]);
            await Dies(card, "Memnite");
        }),
        ["Hidden Path"] = new(["Green creatures have forestwalk."], async card =>
        {
            await Walks(card, "Forest", In.Yours("Grizzly Bears"));
            await Walks(card, "Forest", In.Theirs("Grizzly Bears"));
            await DoesNotWalk(card, "Forest", In.Yours("Hill Giant"));
        }),
        ["Jacques le Vert"] = new(["Green creatures you control get +0/+2."], card => Sized(card, (0, 2),
            [In.Self, In.Yours("Grizzly Bears")], [In.Yours("Hill Giant"), In.Theirs("Grizzly Bears")])),
        ["Kaysa"] = new(["Green creatures you control get +1/+1."], card => Sized(card, (1, 1),
            [In.Self, In.Yours("Grizzly Bears")], [In.Yours("Hill Giant"), In.Theirs("Grizzly Bears")])),
        ["Kobold Drill Sergeant"] = new(["Other Kobold creatures you control get +0/+1 and have trample."], async card =>
        {
            await Sized(card, (0, 1), [In.Yours("Hill Giant", CardSubtype.Kobold)],
                [In.Self, In.Yours("Hill Giant"), In.Theirs("Hill Giant", CardSubtype.Kobold)]);
            await Tramples(card, In.Yours("Hill Giant", CardSubtype.Kobold));
            await DoesNotTrample(card, In.Yours("Hill Giant"));
            await DoesNotTrample(card, In.Theirs("Hill Giant", CardSubtype.Kobold));
        }),
        ["Kobold Overlord"] = new(["First strike", "Other Kobold creatures you control have first strike."], async card =>
        {
            await StrikesFirst(card, In.Self);
            await StrikesFirst(card, In.Yours("Grizzly Bears", CardSubtype.Kobold));
            await DoesNotStrikeFirst(card, In.Yours("Grizzly Bears"));
            await DoesNotStrikeFirst(card, In.Theirs("Grizzly Bears", CardSubtype.Kobold));
        }),
        ["Kongming, \"Sleeping Dragon\""] = new(["Other creatures you control get +1/+1."], card => Sized(card, (1, 1),
            [In.Yours("Grizzly Bears")], [In.Self, In.Theirs("Grizzly Bears")])),
        ["Meng Huo, Barbarian King"] = new(["Other green creatures you control get +1/+1."], card => Sized(card, (1, 1),
            [In.Yours("Grizzly Bears")], [In.Self, In.Yours("Hill Giant"), In.Theirs("Grizzly Bears")])),
        ["Mightstone"] = new(["Attacking creatures get +1/+0."], async card =>
        {
            await Hits(card, In.Yours("Grizzly Bears"), 3);
            await Hits(card, In.Theirs("Grizzly Bears"), 3);
            await Sized(card, (0, 0), [], [In.Yours("Grizzly Bears"), In.Theirs("Grizzly Bears")]);
        }),
        ["Okoye, Dora Milaje Leader"] = new(
            ["When Okoye enters, create two 1/1 white Soldier creature tokens.", "Attacking creature tokens you control have first strike."],
            OkoyePlays),
        ["Orcish Oriflamme"] = new(["Attacking creatures you control get +1/+0."], async card =>
        {
            await Hits(card, In.Yours("Grizzly Bears"), 3);
            await Hits(card, In.Theirs("Grizzly Bears"), 2);
            await Sized(card, (0, 0), [], [In.Yours("Grizzly Bears")]);
        }),
        ["Pride of the Perfect"] = new(["Elves you control get +2/+0."], card => Sized(card, (2, 0),
            [In.Yours("Llanowar Elves")], [In.Yours("Grizzly Bears"), In.Theirs("Llanowar Elves")])),
        ["Primary Unimatrix Adjunct"] = new(["Artifact creatures you control have double strike."], async card =>
        {
            await Hits(card, In.Self, 2, times: 2);
            await Hits(card, In.Yours("Memnite"), 1, times: 2);
            await Hits(card, In.Yours("Grizzly Bears"), 2);
            await Hits(card, In.Theirs("Memnite"), 1);
        }),
        ["Serra Aviary"] = new(["Creatures with flying get +1/+1."], card => Sized(card, (1, 1),
            [In.Yours("Storm Crow"), In.Theirs("Storm Crow")], [In.Yours("Grizzly Bears")])),
        ["Spidersilk Armor"] = new(["Creatures you control get +0/+1 and have reach."], async card =>
        {
            await Sized(card, (0, 1), [In.Yours("Grizzly Bears")], [In.Theirs("Grizzly Bears")]);
            await BlocksAFlyer(card, yours: true, can: true);
            await BlocksAFlyer(card, yours: false, can: false);
        }),
        ["Stronghold Taskmaster"] = new(["Other black creatures get -1/-1."], card => OtherBlackShrinks(card)),
        ["Training Regimen"] = new(
            ["Creatures you control with +1/+1 counters on them have trample.",
                "At the beginning of combat on your turn, put a +1/+1 counter on target creature you control."],
            RegimenPlays),
        ["Ultron, Machine Overlord"] = new(["Flying", "Other Robots and Constructs you control get +2/+2."], async card =>
        {
            await Flies(card);
            await Sized(card, (2, 2), [In.Yours("Phyrexian Walker"), In.Yours("Grizzly Bears", CardSubtype.Robot)],
                [In.Self, In.Yours("Grizzly Bears"), In.Theirs("Phyrexian Walker"), In.Theirs("Grizzly Bears", CardSubtype.Robot)]);
        }),
        ["Urborg Shambler"] = new(["Other black creatures get -1/-1."], card => OtherBlackShrinks(card)),
        ["Zuberi, Golden Feather"] = new(["Flying", "Other Griffin creatures get +1/+1."], async card =>
        {
            await Flies(card);
            await Sized(card, (1, 1), [In.Yours("Assault Griffin"), In.Theirs("Assault Griffin")],
                [In.Self, In.Yours("Grizzly Bears")]);
        }),
    };

    public static TheoryData<string> Names() => new(Cards.Keys.Order(StringComparer.Ordinal));

    [Theory, ExpectsContainedFault]
    [MemberData(nameof(Names))]
    public async Task EveryPrintedLineOfTheCardDoesWhatItSays(string name)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!.Split('\n')
            .Select(line => Reminder.Replace(line, "").Trim());
        printed.Should().Equal(Cards[name].Lines, "every printed line is played");
        await Cards[name].Play(name);
    }

    /// <summary>Which permanent a clause is looked at on: the card itself, or another card on one side, maybe given a
    /// creature type.</summary>
    private sealed record In(string? Name, bool Opponent, CardSubtype? Type)
    {
        public static readonly In Self = new(null, false, null);
        public static In Yours(string name, CardSubtype? type = null) => new(name, false, type);
        public static In Theirs(string name, CardSubtype? type = null) => new(name, true, type);
        public override string ToString() => Name is null ? "the card" : $"{(Opponent ? "their" : "your")} {Type} {Name}";
    }

    private sealed record Board(TestGame Game, Permanent Card, Permanent Subject) : IDisposable
    {
        public Player Controller => Subject.Controller!;
        public Player Other => Controller == Game.Alice ? Game.Bob : Game.Alice;
        public void Dispose() => Game.Dispose();
    }

    // The card is cast for its printed cost and resolves, with what its entry asks for answered by nobody.
    private static async Task<Permanent> CastIt(TestGame game, string name, params object[] targets)
    {
        var cost = EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!.Replace("{", "").Replace("}", "");
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, cost);
        if (targets.Length > 0) game.Script(game.Alice).QueueTargets(targets);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue($"{name} is cast");
        await game.ResolveAsync();
        game.CheckStateBasedActions();
        card.Zone.Should().Be(ZoneType.Battlefield, $"{name} resolved");
        return (Permanent)card;
    }

    private static async Task<Board> With(string name, In on)
    {
        var game = NewGame();
        var subject = on.Name is null ? null : (Permanent)game.Place(on.Opponent ? game.Bob : game.Alice, on.Name);
        var card = await CastIt(game, name);
        subject ??= card;
        if (on.Type is { } type) game.Services.Effects.Register(TypeEffects.AddSubtype(subject, type));
        return new Board(game, card, subject);
    }

    private static async Task Sized(string name, (int Power, int Toughness) by, In[] reached, In[] leftOut)
    {
        foreach (var (on, change) in reached.Select(on => (on, by)).Concat(leftOut.Select(on => (on, (0, 0)))))
        {
            var (plainPower, plainToughness) = Printed(on.Name ?? name);
            using var board = await With(name, on);
            (board.Subject.GetEffectivePower(), board.Subject.GetEffectiveToughness())
                .Should().Be((plainPower + change.Item1, plainToughness + change.Item2), $"{name} on {on}");
        }
    }

    private static (int, int) Printed(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        return (int.Parse(card.Power!), int.Parse(card.Toughness!));
    }

    private static async Task Dies(string name, string fragile)
    {
        using var game = NewGame();
        var creature = (Permanent)game.Place(game.Alice, fragile);
        await CastIt(game, name);
        creature.Zone.Should().Be(ZoneType.Graveyard, $"{name} leaves {fragile} no toughness (CR 704.5f)");
    }

    private static async Task OtherBlackShrinks(string name)
    {
        await Sized(name, (-1, -1), [In.Yours("Gravedigger"), In.Theirs("Gravedigger")], [In.Self, In.Yours("Grizzly Bears")]);
    }

    private static async Task Flies(string name)
    {
        using var board = await With(name, In.Self);
        var ground = (Permanent)board.Game.Place(board.Other, "Grizzly Bears");
        var fought = await Fight(board.Game, board.Controller, [board.Card], (ground, board.Card));
        fought.Attacked(board.Card).Should().BeTrue();
        fought.Blocks.Should().BeEmpty($"{name} has flying");
        fought.Refused.Should().ContainSingle().Which.Should().Contain("flying");
    }

    private static Task Vigilant(string name, In on) => Tapped(name, on, tapped: false);

    private static Task NotVigilant(string name, In on) => Tapped(name, on, tapped: true);

    private static async Task Tapped(string name, In on, bool tapped)
    {
        using var board = await With(name, on);
        var fought = await Fight(board.Game, board.Controller, [board.Subject]);
        fought.Attacked(board.Subject).Should().BeTrue($"{name}: {on} attacks");
        board.Subject.IsTapped.Should().Be(tapped, $"{name}: {on} and vigilance");
    }

    private static Task Walks(string name, string land, In on) => Walk(name, land, on, unblockable: true);

    private static Task DoesNotWalk(string name, string land, In on) => Walk(name, land, on, unblockable: false);

    // CR 702.14c: unblockable while the defender controls the land, and only then.
    private static async Task Walk(string name, string land, In on, bool unblockable)
    {
        foreach (var hasLand in new[] { true, false })
        {
            using var board = await With(name, on);
            var blocker = (Permanent)board.Game.Place(board.Other, "Ornithopter");
            if (hasLand) board.Game.Place(board.Other, land);
            var fought = await Fight(board.Game, board.Controller, [board.Subject], (blocker, board.Subject));
            fought.Attacked(board.Subject).Should().BeTrue($"{name}: {on} attacks");
            fought.Blocked(blocker, board.Subject).Should().Be(!(unblockable && hasLand), $"{name}: {on}, defender {(hasLand ? "with" : "without")} a {land}");
        }
    }

    private static async Task Targeted(string name, In on, bool byOpponent, bool byController)
    {
        using var board = await With(name, on);
        var theirs = board.Game.Place(board.Other, "Lightning Bolt", ZoneType.Hand);
        var own = board.Game.Place(board.Controller, "Lightning Bolt", ZoneType.Hand);
        Targetability.CanTarget(board.Subject, board.Other, theirs).Should().Be(byOpponent, $"{name}: {on}, an opponent's spell");
        Targetability.CanTarget(board.Subject, board.Controller, own).Should().Be(byController, $"{name}: {on}, its controller's spell");
    }

    private static Task Tramples(string name, In on) => Trample(name, on, tramples: true);

    private static Task DoesNotTrample(string name, In on) => Trample(name, on, tramples: false);

    // CR 702.19b: the rest goes to the player.
    private static async Task Trample(string name, In on, bool tramples)
    {
        using var board = await With(name, on);
        var chump = (Permanent)board.Game.Place(board.Other, "Memnite");
        var power = board.Subject.GetEffectivePower();
        var fought = await Fight(board.Game, board.Controller, [board.Subject], (chump, board.Subject));
        fought.Blocked(chump, board.Subject).Should().BeTrue();
        var through = fought.DealtBy(board.Subject, board.Other);
        if (tramples) through.Should().BeGreaterThan(0, $"{name}: {on} tramples with power {power}");
        else through.Should().Be(0, $"{name}: {on} does not trample");
    }

    private static Task StrikesFirst(string name, In on) => FirstStrike(name, on, first: true);

    private static Task DoesNotStrikeFirst(string name, In on) => FirstStrike(name, on, first: false);

    // CR 702.7b: a blocker it kills first deals it no damage.
    private static async Task FirstStrike(string name, In on, bool first)
    {
        using var board = await With(name, on);
        var blocker = (Permanent)board.Game.Place(board.Other, "Memnite");
        var fought = await Fight(board.Game, board.Controller, [board.Subject], (blocker, board.Subject));
        fought.Blocked(blocker, board.Subject).Should().BeTrue();
        blocker.Zone.Should().Be(ZoneType.Graveyard);
        fought.DealtBy(blocker, board.Subject).Should().Be(first ? 0 : 1, $"{name}: {on} and first strike");
    }

    private static async Task Hits(string name, In on, int damage, int times = 1)
    {
        using var board = await With(name, on);
        var fought = await Fight(board.Game, board.Controller, [board.Subject]);
        fought.DealtBy(board.Subject, board.Other).Should().Be(damage * times, $"{name}: {on} attacking");
        fought.Damage.Count(d => ReferenceEquals(d.Source, board.Subject)).Should().Be(times, $"{name}: {on} deals damage {times} time(s)");
    }

    private static async Task BlocksAFlyer(string name, bool yours, bool can)
    {
        var on = yours ? In.Yours("Grizzly Bears") : In.Theirs("Grizzly Bears");
        using var board = await With(name, on);
        var crow = (Permanent)board.Game.Place(board.Other, "Storm Crow");
        var fought = await Fight(board.Game, board.Other, [crow], (board.Subject, crow));
        fought.Attacked(crow).Should().BeTrue();
        fought.Blocked(board.Subject, crow).Should().Be(can, $"{name}: {on} and reach");
    }

    private static async Task SupervisorPlays(string name)
    {
        // The entry's counter goes on any creature, an opponent's too; only a creature of yours with a counter tramples.
        foreach (var opponent in new[] { false, true })
        {
            using var game = NewGame();
            var giant = (Permanent)game.Place(opponent ? game.Bob : game.Alice, "Hill Giant");
            await CastIt(game, name, giant);
            giant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
            giant.HasEffectiveKeyword("Trample").Should().Be(!opponent);
            var blocker = (Permanent)game.Place(opponent ? game.Alice : game.Bob, "Memnite");
            var fought = await Fight(game, opponent ? game.Bob : game.Alice, [giant], (blocker, giant));
            fought.DealtBy(giant, opponent ? game.Alice : game.Bob).Should().Be(opponent ? 0 : 3);
        }

        // Any counter counts, and a creature without one has no trample.
        using var other = NewGame();
        var bears = (Permanent)other.Place(other.Alice, "Grizzly Bears");
        var plain = (Permanent)other.Place(other.Alice, "Grizzly Bears");
        var marked = (Permanent)other.Place(other.Alice, "Siege Mastodon");
        var card = await CastIt(other, name, bears);
        CountersService.Add(marked, CounterType.MinusOneMinusOne, 1);
        marked.HasEffectiveKeyword("Trample").Should().BeTrue();
        plain.HasEffectiveKeyword("Trample").Should().BeFalse();
        card.HasEffectiveKeyword("Trample").Should().BeFalse();
    }

    private static async Task OkoyePlays(string name)
    {
        foreach (var attackWithAToken in new[] { true, false })
        {
            using var game = NewGame();
            var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            await CastIt(game, name);
            var tokens = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken).ToList();
            tokens.Should().HaveCount(2);
            tokens.Should().OnlyContain(t => t.Name.Contains("Soldier") && t.GetEffectivePower() == 1 && t.GetEffectiveToughness() == 1
                && CurrentTypes.HasSubtype(t, CardSubtype.Soldier) && !t.HasEffectiveKeyword("First strike"));
            tokens.Should().OnlyContain(t => t.GetEffectiveColors().Contains(Majik.Core.ValueObjects.ManaColor.White));

            var attacker = attackWithAToken ? tokens[0] : bears;
            var blocker = (Permanent)game.Place(game.Bob, "Memnite");
            var fought = await Fight(game, game.Alice, [attacker], (blocker, attacker));
            fought.Blocked(blocker, attacker).Should().BeTrue();
            blocker.Zone.Should().Be(ZoneType.Graveyard);
            fought.DealtBy(blocker, attacker).Should().Be(attackWithAToken ? 0 : 1);
        }
    }

    private static async Task RegimenPlays(string name)
    {
        // Your combat: the counter goes on your creature, which then tramples in that combat.
        using var game = NewGame();
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        var plain = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await CastIt(game, name);
        var blocker = (Permanent)game.Place(game.Bob, "Memnite");
        game.Script(game.Alice).QueueTargets([giant]);
        var fought = await Fight(game, game.Alice, [giant], (blocker, giant));
        giant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        fought.DealtBy(giant, game.Bob).Should().Be(3);
        plain.HasEffectiveKeyword("Trample").Should().BeFalse();

        // An opponent's combat puts no counter, and their creature with a counter has no trample.
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        CountersService.Add(theirs, CounterType.PlusOnePlusOne, 1);
        await Fight(game, game.Bob, [theirs]);
        giant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        plain.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        theirs.HasEffectiveKeyword("Trample").Should().BeFalse();
    }
}
