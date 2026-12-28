using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SacrificeUnlessEffectGame : TriggeredEffectGame
{
    private const string Unless = " unless you pay ";
    internal override string Id => "sacrifice-unless";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "sacrifice it unless you pay {1}");

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var cut = effect.IndexOf(Unless, StringComparison.Ordinal);
        return cut >= 0 && effect[..cut] is "sacrifice ~" or "sacrifice it"
            && ManaCostFamily.IsFixedCost(effect[(cut + Unless.Length)..].TrimEnd('.'))
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var effect = words.OwnWords!;
        var price = ManaCost.Parse(effect[(effect.IndexOf(Unless, StringComparison.Ordinal) + Unless.Length)..].TrimEnd('.'));
        foreach (var (name, count) in new[]
        {
            ("Plains", price.White), ("Island", price.Blue), ("Swamp", price.Black),
            ("Mountain", price.Red), ("Forest", price.Green), ("Wastes", price.Generic + 1),
        })
            for (var i = 0; i < count; i++) game.Place(you, name);
        game.Script(you).OtherDeclarativeYesNoAnswer = question =>
        {
            Assert.Contains($"pay {price.ToBraceString()} or sacrifice ", question);
            return false;
        };
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        foreach (var source in named)
            Assert.Equal(firings == 0 ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
    }
}
