using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The whole-card witness for group removal. The expected group comes from the printed words and the game board.</summary>
internal sealed class GroupRemovalEffectGame : TriggeredEffectGame
{
    private const string Destroy = "destroy ";
    private const string Exile = "exile ";
    private const string They = ". They can't be regenerated";
    private const string It = ". It can't be regenerated";

    internal override string Id => "group-removal";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "destroy all tapped creatures");

    internal override TriggeredWords? Read(string trigger, string effect) => ReadGroup(trigger, effect, this);

    internal static TriggeredWords? ReadGroup(string trigger, string effect, GroupRemovalEffectGame? game = null)
    {
        var verb = effect.StartsWith(Destroy, StringComparison.Ordinal) ? Destroy
            : effect.StartsWith(Exile, StringComparison.Ordinal) ? Exile : null;
        if (verb is null || GroupRemovalFamily.ReadRemoval(SliceInfo.Sentence(effect) + ".") is not { } removal)
            return null;
        var suffix = effect.EndsWith(They, StringComparison.Ordinal) ? They
            : effect.EndsWith(It, StringComparison.Ordinal) ? It : "";
        return new(trigger, effect[verb.Length..^suffix.Length], 0, 0, [], null, 0, [])
        {
            Own = game ?? new GroupRemovalEffectGame(),
            Destroys = true,
            Exiles = removal is EffectDef.Exile,
        };
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        foreach (var seat in game.Players)
        {
            game.Place(seat, "Sol Ring");
            game.Place(seat, "Seal of Fire");
            ((Permanent)game.Place(seat, "Grizzly Bears")).Tap();
        }
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var zone = firings == 0 ? ZoneType.Battlefield : words.Exiles ? ZoneType.Exile : ZoneType.Graveyard;
        Assert.All(named, permanent => Assert.Equal(zone, permanent.Zone));
    }
}
