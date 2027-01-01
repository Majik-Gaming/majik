using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Independent expectations for one sentence of damage that names a chosen player's creatures, two amounts, or an amount for
/// each Aura on a creature: one hit for each object, with the sum of the amounts that name it (CR 608.2f). Every seat has one
/// creature of each kind a sentence tells apart, and one planeswalker.
/// </summary>
internal sealed partial record SentenceDamageWords(IReadOnlyList<SentenceDamageWords.Half> Halves, bool PerAura)
{
    internal sealed record Half(string Amount, string To);

    private const string TheirCreatures = "each creature target opponent controls";
    private const string TheirNonartifacts = "each nonartifact creature target opponent controls";
    private const string PlayerOrWalker = "target player or planeswalker";

    private static readonly string[] Groups =
    [
        TheirCreatures, TheirNonartifacts, PlayerOrWalker, "each nonblack creature", "each green creature",
        "each creature with flying", "each blue creature", "each attacking creature", "you and each creature you control",
        "each creature that player or that planeswalker's controller controls", "target player",
        "each creature that player controls", "any target",
    ];

    [GeneratedRegex(@"\A[^.]+? deals (?<n>[0-9]+|X) damage to (?<to>.+?)"
        + @"(?: and (?:an additional )?(?<m>[0-9]+)(?: additional)? damage to (?<also>.+?))?\.?\z")]
    private static partial Regex Printed();

    [GeneratedRegex(@"\A[^.]+? deals (?<n>[0-9]+) damage to each creature for each Aura attached to that creature\.?\z")]
    private static partial Regex Auras();

    internal static SentenceDamageWords? Read(string words)
    {
        if (Auras().Match(words) is { Success: true } aura)
            return new([new(aura.Groups["n"].Value, "each creature")], PerAura: true);
        var printed = Printed().Match(words);
        if (!printed.Success) return null;
        List<Half> halves = [new(printed.Groups["n"].Value, printed.Groups["to"].Value)];
        if (printed.Groups["also"].Success) halves.Add(new(printed.Groups["m"].Value, printed.Groups["also"].Value));
        return halves.TrueForAll(half => Groups.Contains(half.To)) ? new(halves, PerAura: false) : null;
    }

    private static Permanent Fixture(TestGame game, Player owner, CardDefinitionBuilder card) =>
        (Permanent)game.Place(owner, DefinitionBuild.Build(card.Build(), owner));

    private static Permanent Creature(TestGame game, Player owner, string name, string cost, params string[] keywords)
    {
        var builder = CardDefinition.Creature($"{name} of {owner.Name}", cost, 1, 100);
        foreach (var keyword in keywords) builder = builder.WithKeyword(keyword);
        return Fixture(game, owner, builder);
    }

    internal BoardSpellGame.Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, int x)
    {
        var creatures = new List<(Permanent Card, string Colors, bool Artifact, bool Flying)>();
        var walkers = new Dictionary<Player, Permanent>();
        foreach (var seat in game.Players)
        {
            creatures.Add((Creature(game, seat, "Plain", ""), "", false, false));
            creatures.Add((Creature(game, seat, "Black", "{B}"), "B", false, false));
            creatures.Add((Creature(game, seat, "Green", "{G}"), "G", false, false));
            creatures.Add((Creature(game, seat, "Blue", "{U}"), "U", false, false));
            creatures.Add((Creature(game, seat, "Blue Flyer", "{U}", "Flying"), "U", false, true));
            creatures.Add((Creature(game, seat, "Flyer", "{W}", "Flying"), "W", false, true));
            var machine = Fixture(game, seat,
                CardDefinition.Creature($"Machine of {seat.Name}", "", 1, 100).WithType(CardType.Artifact));
            creatures.Add((machine, "", true, false));
            var walker = Fixture(game, seat, CardDefinition.Planeswalker($"Walker of {seat.Name}", "", 100));
            if (walker.Counters.Count(CounterType.Loyalty) == 0) walker.Counters.Add(CounterType.Loyalty, 100);
            walkers[seat] = walker;
        }

        var auras = new Dictionary<Permanent, int>();
        if (PerAura)
            foreach (var seat in game.Players)
            {
                var own = creatures.Where(c => c.Card.Controller == seat).Select(c => c.Card).Take(2).ToArray();
                foreach (var (host, count) in new[] { (own[0], 2), (own[1], 1) })
                {
                    for (var i = 0; i < count; i++)
                    {
                        var aura = (Permanent)game.Place(i == 0 ? seat : foe, "Holy Strength");
                        using (game.Game.EnterScope()) aura.AttachTo(host);
                    }

                    auras[host] = count;
                }
            }

        var attacker = creatures.First(c => c.Card.Controller == foe).Card;
        if (Halves.Any(half => half.To == "each attacking creature"))
        {
            attacker.ClearSummoningSickness();
            game.SetTurn(foe, StateMachine.StepStateType.DeclareAttackers);
            using var scope = game.Game.EnterScope();
            LiveAttack.Declare(foe, casters[0], [attacker]);
        }

        var pinged = creatures.First(c => c.Card.Controller == foe && c.Colors == "").Card;
        var opponents = game.Players.Where(p => game.Game.AreOpponents(casters[0].Id, p.Id)).Cast<object>().ToArray();
        List<BoardSpellGame.TargetSlot> slots = [];
        foreach (var half in Halves)
        {
            switch (half.To)
            {
                case TheirCreatures or TheirNonartifacts:
                    slots.Add(new([foe], opponents));
                    break;
                case PlayerOrWalker:
                    slots.Add(new([walkers[foe]], [.. game.Players, .. walkers.Values]));
                    break;
                case "target player":
                    slots.Add(new([foe], [.. game.Players]));
                    break;
                case "any target":
                    slots.Add(new([pinged], null));
                    break;
            }
        }

        var hits = game.Record<DamageDealtEvent>();
        var life = game.Players.ToDictionary(seat => seat, seat => seat.LifeTotal);

        IEnumerable<object> Named(Player you, string to) => to switch
        {
            // CR 608.2b: a copy that keeps "target opponent" on its own controller has no legal target there.
            TheirCreatures => you == foe ? [] : creatures.Where(c => c.Card.Controller == foe).Select(c => c.Card),
            TheirNonartifacts => you == foe ? []
                : creatures.Where(c => c.Card.Controller == foe && !c.Artifact).Select(c => c.Card),
            "each nonblack creature" => creatures.Where(c => c.Colors != "B").Select(c => c.Card),
            "each green creature" => creatures.Where(c => c.Colors == "G").Select(c => c.Card),
            "each blue creature" => creatures.Where(c => c.Colors == "U").Select(c => c.Card),
            "each creature with flying" => creatures.Where(c => c.Flying).Select(c => c.Card),
            "each attacking creature" => [attacker],
            "you and each creature you control" => [you, .. creatures.Where(c => c.Card.Controller == you).Select(c => c.Card)],
            PlayerOrWalker => [walkers[foe]],
            "each creature that player or that planeswalker's controller controls" or "each creature that player controls"
                => creatures.Where(c => c.Card.Controller == foe).Select(c => c.Card),
            "target player" => [foe],
            "any target" => [pinged],
            "each creature" => creatures.Select(c => c.Card),
            _ => throw new InvalidOperationException($"No damage game knows '{to}'."),
        };

        var expected = casters.SelectMany(you => Halves
            .SelectMany(half =>
            {
                var amount = half.Amount == "X" ? x : int.Parse(half.Amount, CultureInfo.InvariantCulture);
                return Named(you, half.To).Select(hit => (Hit: hit,
                    Amount: PerAura ? amount * (hit is Permanent creature ? auras.GetValueOrDefault(creature) : 0) : amount));
            })
            .GroupBy(hit => hit.Hit)
            .Select(group => (Hit: group.Key, Amount: group.Sum(hit => hit.Amount)))
            .Where(hit => hit.Amount > 0)).ToArray();
        var lifeAfter = life.Select(seat =>
            seat.Value - expected.Where(hit => ReferenceEquals(hit.Hit, seat.Key)).Sum(hit => hit.Amount));

        return new BoardSpellGame.Board(
            () => Summarize(hits.Select(CountDamageWords.FromPacket), life.Keys.Select(seat => seat.LifeTotal)),
            Summarize(expected.Select(hit => CountDamageWords.Receipt(hit.Hit, hit.Amount)), lifeAfter))
        {
            Slots = slots.Count > 0 ? slots : null,
        };

        static string Summarize(IEnumerable<string> events, IEnumerable<int> life) =>
            string.Join(", ", events.Order(StringComparer.Ordinal)) + " / " + string.Join(", ", life);
    }
}
