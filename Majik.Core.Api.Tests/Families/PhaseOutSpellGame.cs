using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PhaseOutSpellGame : BoardSpellGame
{
    internal const string Partition = "phase-out";
    internal const string Example = "target artifact, creature, or land phases out";
    internal const string AfterCounters = "put a +1/+1 counter on target creature. It phases out";

    internal override string Row => Partition;
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words => Example;
    internal override IEnumerable<string> OtherWords =>
        ["target creature phases out until your next turn", "all creatures phase out", "target creature phases in"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var on = words.IndexOf(" on ", StringComparison.Ordinal);
        var sentence = words.IndexOf(". ", StringComparison.Ordinal);
        var counters = words.StartsWith("put ", StringComparison.Ordinal) && on >= 0 && sentence > on
            ? PutCountersEffectFamily.ReadCounter(words["put ".Length..on], onSource: false) : null;
        var noun = counters is null ? words[..words.LastIndexOf(" phase", StringComparison.Ordinal)]
            : words[(on + " on ".Length)..sentence];
        var many = noun.StartsWith("any number of ", StringComparison.Ordinal);
        var read = TapWordsRead.Of("Tap " + (many ? "up to two " + noun["any number of ".Length..] : noun));
        var selected = new List<Permanent>();
        var decoys = new List<Permanent>();
        var side = read.Side == "you control" ? casters[0] : foe;
        selected.AddRange(read.Put(game, side, read.Count));
        decoys.AddRange(read.Put(game, side, 1));

        var kind = counters?.Counter ?? CounterType.PlusOnePlusOne;
        return new Board(
            () => string.Join(",", selected.Concat(decoys).Select(p => $"{p.IsPhasedOut}/{p.Counters.Count(kind)}")),
            string.Join(",", Enumerable.Repeat($"True/{counters?.Count ?? 0}", selected.Count)
                .Concat(Enumerable.Repeat("False/0", decoys.Count))))
        {
            Chosen = [.. selected],
        };
    }
}
