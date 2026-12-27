using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class AttachedHitLifeReturnEffectGame : TriggeredEffectGame
{
    internal const string Return = "and you may return up to one target creature card from your graveyard to your hand";

    [GeneratedRegex(@"^you gain (?<life>[1-9][0-9]*) life " + Return + "$")]
    private static partial Regex LifeAndReturn();

    internal override string Id => "attached-hit-life-return";

    internal override (string Trigger, string Effect) Example =>
        (AttachedCombatDamageEventGame.Equipped, "you gain 3 life " + Return);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == AttachedCombatDamageEventGame.Equipped && LifeAndReturn().Match(effect) is { Success: true } words
            ? new(trigger, "~", 0, 0, [], null, 0, [])
            {
                Gains = int.Parse(words.Groups["life"].Value, CultureInfo.InvariantCulture),
                Own = this,
            }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var eligible = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(you, "Island", ZoneType.Graveyard);
        foreach (var other in game.Players.Where(seat => seat != you))
            game.Place(other, "Grizzly Bears", ZoneType.Graveyard);

        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
            Assert.Same(eligible, Assert.Single(request.LegalCandidates));
            return [eligible];
        };
        game.Script(you).QueueYesNo(true);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var returned = seat == mine ? firings : 0;
            Assert.Equal(was[seat].Life + returned * words.Gains, now[seat].Life);
            Assert.Equal(was[seat].Hand.Concat(Enumerable.Repeat("Grizzly Bears", returned)).Order(), now[seat].Hand.Order());
            Assert.Equal(was[seat].Library, now[seat].Library);
            Assert.Equal(was[seat].Exile, now[seat].Exile);
        }
    }
}
