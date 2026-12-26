using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GroupGoadSpellGame : BoardSpellGame
{
    internal override string Row => "group-goad";
    internal override string Words => "goad all creatures you don't control";

    internal override IEnumerable<string> OtherWords =>
    [
        "goad target creature", "goad all creatures", "goad all creatures you control",
        "goad all other creatures you don't control",
        "goad all creatures your opponents control. Until your next turn, those creatures can't block",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var creatures = game.Players.Select(seat => (Seat: seat, Card: (Permanent)Put(game, seat, "Grizzly Bears"))).ToArray();
        var lands = game.Players.Select(seat => (Permanent)Put(game, seat, "Forest")).ToArray();
        string State(IEnumerable<string> goaders) => string.Join(" | ", goaders);
        string Seats(IEnumerable<Guid> goaders) => string.Join(",", goaders.Order());
        string Observe(Permanent permanent) => Seats(game.Game.GoaderIdsInTurnOrder(permanent) ?? []);
        // These family games are free-for-all, where each other seat is an opponent (CR 102.2).
        return new(() => State(creatures.Select(creature => Observe(creature.Card)).Concat(lands.Select(Observe))),
            State(creatures.Select(creature => Seats(casters.Where(caster => caster != creature.Seat).Select(caster => caster.Id)))
                .Concat(lands.Select(_ => ""))));
    }
}
