using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The controller may give up part of their board to keep a permanent (CR 118.12a, 701.21a).</summary>
internal sealed class SacrificePriceEffectGame : TriggeredEffectGame
{
    private const string Unless = " unless you sacrifice ";
    internal override string Id => "sacrifice-price";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "sacrifice it unless you sacrifice a Forest");

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var split = effect.IndexOf(Unless, StringComparison.Ordinal);
        return split > 0 && effect[..split] is "sacrifice ~" or "sacrifice it"
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;
    }

    private static string Price(TriggeredWords words)
    {
        var effect = words.OwnWords!;
        return effect[(effect.IndexOf(Unless, StringComparison.Ordinal) + Unless.Length)..];
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        SacrificePriceFixture.Fund(game, you, Price(words), times: 2);
        SacrificePriceFixture.Observe(game);
        game.Script(you).OtherDeclarativeYesNoAnswer = question => question.Contains(" or sacrifice ", StringComparison.Ordinal)
            ? false : null;
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var offers = SacrificePriceFixture.Observe(game).Entries.Select(entry => entry.Decision).OfType<YesNo>()
            .Where(question => question.Offer is { IfUnpaid: Majik.Core.Players.Agents.UnpaidConsequence.SacrificePermanent });
        Assert.Equal(firings, offers.Count());
        Assert.All(offers, question => Assert.Contains($": sacrifice {Price(words)} or sacrifice ", question.Offer!.Question));
        foreach (var source in named)
            Assert.Equal(firings == 0 ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
    }
}
