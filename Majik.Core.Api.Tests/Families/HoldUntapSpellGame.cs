using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the hold-untap row (CR 701.26a, 502.3): the chosen creatures are tapped and held for their
/// controller's next untap step, and no other permanent is.</summary>
internal sealed class HoldUntapSpellGame : BoardSpellGame
{
    internal override string Row => "hold-untap";
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words =>
        "tap up to two target creatures. Those creatures don't untap during their controller's next untap step";
    internal override IEnumerable<string> OtherWords =>
    [
        "tap up to two target creatures", "tap target creature. It doesn't untap during your next untap step",
        "tap target creature. It doesn't untap during its controller's next untap step",
        "tap all creatures. Those creatures don't untap during their controller's next untap step",
        "tap all creatures target player controls. Those creatures don't untap during that player's next untap step",
        "tap all creatures target player controls. Those lands don't untap during that player's next untap step",
        "tap all creatures target player controls. Those creatures don't untap during their controller's next untap step",
        "tap all creatures target opponent controls. Those creatures don't untap during that player's next untap step",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var tapped = words[..words.IndexOf('.', StringComparison.Ordinal)];
        var group = TapGroupBoard.Aims(tapped);
        var board = group
            ? TapGroupSpellGame.ArrangeGroup(game, casters, foe, tapped)
            : TapSpellBoard.Of(game, casters, foe, tapped);
        var chosen = group
            ? foe.Zones.Battlefield.GetCards().Creatures().ToArray()
            : board.Chosen.Cast<Permanent>().ToArray();
        IEnumerable<Permanent> Held() => game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(p => UntapStepRestrictions.ShouldSkipUntap(p, p.Controller!));
        string Names(IEnumerable<Permanent> held) => string.Join(",", held.Select(p => p.Name).Order(StringComparer.Ordinal));
        return board with
        {
            Observe = () => $"{board.Observe()} held:{Names(Held())}",
            Expected = $"{board.Expected} held:{Names(chosen)}",
        };
    }
}
