using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GainControlSpellGame : BoardSpellGame
{
    internal const string Partition = "gain-control";

    internal override string Row => Partition;
    internal override string Words => "gain control of target creature with mana value X or less";
    internal override bool SharesItsBoardWithMutants => true;
    internal override bool TargetsAnOpponent(string words) => words.StartsWith("target opponent ", StringComparison.Ordinal);
    internal override IEnumerable<string> OtherWords =>
    [
        "gain control of its controller",
        "gain control of target creature with mana value X or less forever",
        "gain control of target creature until your next turn",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        if (words.StartsWith("for each opponent, ", StringComparison.Ordinal)) return EachOpponent(game, casters, words);
        if (words == "gain control of all permanents you own") return ReturnYourPermanents(game, casters);
        if (words == "gain control of each noncommander creature with mana value 3 or less")
            return Noncommanders(game, casters[0], foe);
        if (words == "gain control of X target creatures and/or planeswalkers")
            return CreaturesAndPlaneswalkers(game, casters[0], foe);
        if (words.StartsWith("target ", StringComparison.Ordinal)) return Give(game, casters[0], foe, words);
        var lesser = (Permanent)Put(game, foe, "Grizzly Bears");
        var exact = (Permanent)Put(game, foe, "Hill Giant");
        if (words.Contains("mana value X", StringComparison.Ordinal))
            exact = (Permanent)Put(game, foe, "Filigree Familiar");
        var greater = (Permanent)Put(game, foe, "Craw Wurm");
        var artifact = (Permanent)Put(game, foe, "Darksteel Myr");
        var black = (Permanent)Put(game, foe, "Vampire Nighthawk");
        var land = (Permanent)Put(game, foe, "Forest");
        var bounded = words.Contains("mana value X", StringComparison.Ordinal);
        var atMost = words.Contains("or less", StringComparison.Ordinal);
        var picked = bounded && !atMost ? exact : lesser;
        List<object> legal = words.Contains("power 2 or less", StringComparison.Ordinal) ? [lesser, artifact, black]
            : words.Contains("monocolored creature", StringComparison.Ordinal) ? [lesser, exact, greater, black]
            : words.Contains("nonartifact, nonblack creature", StringComparison.Ordinal) ? [lesser, exact, greater]
            : !bounded ? [lesser, exact, greater, artifact, black]
            : atMost ? [lesser, exact, artifact, black] : [exact, artifact, black];
        picked.Tap();
        var winner = casters[0];

        return new Board(() => $"{picked.Controller!.Id} {picked.IsTapped} {picked.HasEffectiveKeyword("Haste")}",
            $"{winner.Id} True False")
        {
            Chosen = [picked],
            Named = legal,
            Then = () =>
            {
                game.Services.Effects.ExpireEndOfTurn();
                // CR 611.2a: with no stated duration this grant survives cleanup. The chosen object stays tapped.
                Assert.Same(foe, picked.Owner);
                Assert.Same(foe, land.Controller);
                Assert.Same(foe, picked == lesser ? exact.Controller : lesser.Controller);
                Assert.Same(foe, greater.Controller);
                return Task.CompletedTask;
            },
        };
    }

    private static Board EachOpponent(TestGame game, IReadOnlyList<Player> casters, string words)
    {
        var name = words.Contains("target artifact", StringComparison.Ordinal) ? "Mind Stone"
            : words.Contains("target permanent", StringComparison.Ordinal) ? "Forest" : "Grizzly Bears";
        var picks = game.Players.Where(seat => seat != casters[0]).Select(seat =>
        {
            var target = (Permanent)Put(game, seat, name);
            var other = (Permanent)Put(game, seat, "Craw Wurm");
            Permanent[] eligible = name == "Forest" ? [target, other] : [target];
            return (Target: target, Other: other, Seat: seat, Eligible: eligible);
        }).ToArray();
        // CR 608.2b, 707.10c: the copy keeps its targets. An opponent's permanent it takes is then
        // ineligible for the original. A permanent already under the copier's control is still the original's to take.
        var winners = picks.Select(p => casters[^1] == p.Seat ? casters[0] : casters[^1]).ToArray();
        return Transfers(game, [.. picks.Select((p, index) => (p.Target, winners[index])),
            .. picks.Select(p => (p.Other, p.Seat))]) with
        {
            Slots = [.. picks.Select(p => new TargetSlot([p.Target], p.Eligible))],
        };
    }

    private static Board ReturnYourPermanents(TestGame game, IReadOnlyList<Player> casters)
    {
        var seats = game.Players;
        var swaps = seats.Select((owner, index) =>
        {
            var land = (Permanent)Put(game, owner, "Forest");
            var borrower = seats[(index + 1) % seats.Count];
            game.Services.Effects.Register(ControlEffects.Gain(land, borrower));
            return (land, casters.Contains(owner) ? owner : borrower);
        }).ToArray();
        return Transfers(game, swaps) with { Slots = [] };
    }

    private static Board Noncommanders(TestGame game, Player caster, Player foe)
    {
        var bear = (Permanent)Put(game, foe, "Grizzly Bears");
        var elf = (Permanent)Put(game, foe, "Llanowar Elves");
        var giant = (Permanent)Put(game, foe, "Hill Giant");
        var land = (Permanent)Put(game, foe, "Forest");
        var commander = WitchsClinicInAGameTests.PutCommander(game, foe);
        return Transfers(game, [(bear, caster), (elf, caster), (giant, foe), (land, foe), (commander, foe)])
            with { Slots = [] };
    }

    private static Board CreaturesAndPlaneswalkers(TestGame game, Player caster, Player foe)
    {
        var walker = (Permanent)Put(game, foe, "Jace Beleren");
        var bear = (Permanent)Put(game, foe, "Grizzly Bears");
        var giant = (Permanent)Put(game, foe, "Hill Giant");
        var unpicked = (Permanent)Put(game, foe, "Llanowar Elves");
        var artifact = (Permanent)Put(game, foe, "Mind Stone");
        return Transfers(game, [(walker, caster), (bear, caster), (giant, caster), (unpicked, foe), (artifact, foe)])
            with { Chosen = [walker, bear, giant], Named = [walker, bear, giant, unpicked] };
    }

    private static Board Transfers(TestGame game, IReadOnlyList<(Permanent Card, Player Controller)> expected)
    {
        var owners = expected.Select(p => p.Card.Owner).ToArray();
        return new Board(() => string.Join(" ", expected.Select(p => p.Card.Controller!.Id)),
            string.Join(" ", expected.Select(p => p.Controller.Id)))
        {
            Then = () =>
            {
                game.Services.Effects.ExpireEndOfTurn();
                Assert.Equal(owners, expected.Select(p => p.Card.Owner));
                return Task.CompletedTask;
            },
        };
    }

    private Board Give(TestGame game, Player caster, Player recipient, string words)
    {
        var given = (Permanent)Put(game, caster, "Grizzly Bears");
        var other = (Permanent)Put(game, recipient, "Hill Giant");
        var stone = (Permanent)Put(game, caster, "Mind Stone");
        var creatures = words.EndsWith("target creature", StringComparison.Ordinal);
        object[] players = [.. game.Players.Where(seat => !TargetsAnOpponent(words) || seat != caster)];

        // CR 608.2b, 611.2a: a copy keeping the original's targets can only change the permanent if both remain legal.
        return new Board(() => given.Controller!.Name, recipient.Name)
        {
            Slots = [new([recipient], players), new([given], creatures ? [given, other] : [given, stone])],
            Then = () =>
            {
                game.Services.Effects.ExpireEndOfTurn();
                Assert.Same(caster, given.Owner);
                Assert.Same(caster, stone.Controller);
                Assert.Same(recipient, other.Controller);
                return Task.CompletedTask;
            },
        };
    }
}
