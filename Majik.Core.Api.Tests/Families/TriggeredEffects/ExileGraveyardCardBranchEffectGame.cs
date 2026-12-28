using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class ExileGraveyardCardBranchEffectGame : TriggeredEffectGame
{
    private const string GraveyardCard = "Grizzly Bears";
    private const string Head = ExileGraveyardCardBranchInstructionGame.Head;

    internal override string Id => "exile-graveyard-card-branch";

    internal override (string Trigger, string Effect) Example =>
        (Head, "exile target card from a graveyard. If it was a land card, add {R} or {G}. Otherwise, you gain 2 life and ~ deals 2 damage to each opponent");

    [GeneratedRegex(@"^exile target card from a graveyard\. If it was a land card, add \{[WUBRG]\} or \{[WUBRG]\}\. Otherwise, you gain (\d+) life and ~ deals (\d+) damage to each opponent$")]
    private static partial Regex Words();

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == Head && Words().IsMatch(effect)
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var target = game.Place(game.Players.First(seat => seat != you), GraveyardCard, ZoneType.Graveyard);
        game.Script(you).QueueTargets([target]);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var numbers = Words().Match(words.OwnWords!);
        var life = int.Parse(numbers.Groups[1].Value, CultureInfo.InvariantCulture);
        var damage = int.Parse(numbers.Groups[2].Value, CultureInfo.InvariantCulture);
        for (var seat = 0; seat < game.Players.Count; seat++)
        {
            var change = game.Players[seat] == you ? life : -damage;
            Assert.Equal(was[seat].Life + change * firings, now[seat].Life);
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
        }
        Assert.Equal(firings, game.Players.SelectMany(seat => seat.Zones.Exile.CardsView).Count(card => card.Name == GraveyardCard));
    }
}
