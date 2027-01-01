using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"return it to the battlefield [tapped] under its owner's control" of the dying source itself (CR 603.10a,
/// 400.7): it is back as a new object, tapped exactly where the words say so.</summary>
internal sealed class SelfReturnEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, Func<Permanent?>> _sources = [];

    internal override string Id => "self-return";
    internal override (string Trigger, string Effect) Example => ("When ~ dies",
        "return it to the battlefield tapped under its owner's control");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == "When ~ dies" && effect is "return it to the battlefield under its owner's control"
            or "return it to the battlefield tapped under its owner's control"
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        _sources.AddOrUpdate(game, source);

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        Assert.Equal(1, firings);
        SameSeats(was, now);
        var died = _sources.GetValue(game, _ => throw new InvalidOperationException("Missing source."))()!;
        var returned = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards())
            .Where(card => card.InstanceId == died.InstanceId).ToArray();
        // CR 111.7, 400.7: a token, or a card that has left the graveyard meanwhile, is not returned.
        if (died.IsToken || died.Zone == ZoneType.Exile)
        {
            Assert.Empty(returned);
            return;
        }

        var back = Assert.IsType<Permanent>(Assert.Single(returned), exactMatch: false);
        Assert.Same(died.Owner, back.Controller);
        Assert.Equal(words.OwnWords!.Contains("tapped", StringComparison.Ordinal), back.IsTapped);
    }
}
