using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 701.26b, 400.7. Whole-card games use the printed normalization of the source's name or type.</summary>
internal sealed class UntapSourceEffectGame : TriggeredEffectGame
{
    internal override string Id => "untap-source";

    internal override (string Trigger, string Effect) Example => ("Whenever you cast a spell", "you may untap ~");

    internal override TriggeredWords? Read(string trigger, string effect) => effect switch
    {
        "untap ~" => new(trigger, "~", 0, 0, [], null, 0, []) { Own = this },
        "you may untap ~" => new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, Optional = true },
        _ => null,
    };

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        foreach (var source in named)
            if (!source.IsTapped) source.Tap();
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        Assert.All(named.Where(source => source.IsPresentOnBattlefield), source => Assert.Equal(firings == 0, source.IsTapped));
    }
}
