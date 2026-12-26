using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class AttackedRecipientEffectGame : TriggeredEffectGame
{
    internal override string Id => "attacked-recipient";

    internal override (string Trigger, string Effect) Example =>
        ("Whenever ~ attacks", "it deals 1 damage to the player or planeswalker it's attacking");

    [GeneratedRegex(@"^(?:it|~) deals ([1-9][0-9]*) damage to the player or planeswalker it's attacking$")]
    private static partial Regex Damage();

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == "Whenever ~ attacks" && Damage().IsMatch(effect)
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        // The whole-card game's declaration sends this creature against the first other seat.
        var defender = game.Players.First(seat => seat != you);
        var amount = int.Parse(Damage().Match(words.OwnWords!).Groups[1].Value, CultureInfo.InvariantCulture);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Life - (game.Players[seat] == defender ? amount * firings : 0), now[seat].Life);
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
        }
    }
}
