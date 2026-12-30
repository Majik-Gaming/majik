using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"You lose 1 life and amass Zombies 1" and "~ deals 1 damage to any target. Then amass Orcs 1" (CR 608.2c,
/// 701.47a): the first instruction, then an Army of yours grows by the number each time. A creature with changeling is an
/// Army, so the counters may go on it and no token is created.</summary>
internal sealed partial class AmassAfterEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, Dictionary<Permanent, int>> _before = [];

    [GeneratedRegex(@"^(?:you lose (?<lose>\d+) life and|~ deals (?<deals>\d+) damage to any target\. Then) "
        + @"amass (?<type>Zombies|Orcs) (?<n>\d+)$")]
    private static partial Regex Words();

    internal override string Id => "amass-after";

    internal override (string Trigger, string Effect) Example =>
        ("At the beginning of your upkeep", "you lose 1 life and amass Zombies 1");

    internal override TriggeredWords? Read(string trigger, string effect) => Words().IsMatch(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    // The damage's target is the opponent, whenever it is asked for.
    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var foe = Foe(game, you);
        var script = game.Script(you);
        var otherwise = script.OtherTargets;
        script.OtherTargets = request => request.LegalCandidates.Contains(foe)
            ? [foe] : otherwise?.Invoke(request) ?? request.LegalCandidates.Take(request.MinTargets).ToArray();
    }

    private static Player Foe(TestGame game, Player you) => game.Players.Last(seat => seat != you);

    private static Permanent[] Armies(TestGame game) => [.. game.Players
        .SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>()
        .Where(card => card.GetEffectiveSubtypes().Contains(CardSubtype.Army))];

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        _before.AddOrUpdate(game, Armies(game).ToDictionary(army => army, army => army.Counters.Count(CounterType.PlusOnePlusOne)));

    internal override bool ChangesUnnamed(Permanent permanent) =>
        permanent.GetEffectiveSubtypes().Contains(CardSubtype.Army);

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var match = Words().Match(words.OwnWords!);
        int Number(string group) => match.Groups[group].Success
            ? int.Parse(match.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        var mine = game.Players.ToList().IndexOf(you);
        var theirs = game.Players.ToList().IndexOf(Foe(game, you));
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var lost = seat == mine ? Number("lose") : seat == theirs ? Number("deals") : 0;
            Assert.Equal(was[seat].Life - lost * firings, now[seat].Life);
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
        }
        Assert.True(_before.TryGetValue(game, out var before));
        var type = match.Groups["type"].Value == "Orcs" ? CardSubtype.Orc : CardSubtype.Zombie;
        var armies = Armies(game);
        Assert.NotEmpty(armies);
        var grown = armies.Select(army => (Army: army, Counters: army.Counters.Count(CounterType.PlusOnePlusOne)
            - before!.GetValueOrDefault(army))).Where(army => army.Counters != 0).ToArray();
        // CR 614.1a: a doubler of yours doubles the counters put on your Army.
        Assert.Equal(Number("n") * firings * (words.Doubler == you ? 2 : 1), grown.Sum(army => army.Counters));
        Assert.All(grown, army =>
        {
            Assert.Same(you, army.Army.Controller);
            Assert.Contains(type, army.Army.GetEffectiveSubtypes());
        });
    }
}
