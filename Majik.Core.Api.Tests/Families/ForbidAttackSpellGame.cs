using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ForbidAttackSpellGame : BoardSpellGame
{
    internal override string Row => ForbidAttackSpellRowName;
    internal override bool SharesItsBoardWithMutants => true;
    internal const string ForbidAttackSpellRowName = "forbid-attack";
    internal override string Words => "until your next turn, creatures can't attack you";

    internal override IEnumerable<string> OtherWords =>
    [
        "until your next turn, creatures can't attack you or planeswalkers you control",
        "until your next turn, creatures with flying can't attack you",
        "creatures can't attack you this turn",
        "creatures can't attack you unless their controller pays {2}",
        "creatures can't attack or block you",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var attackers = game.Players.Select(seat => (Permanent)Put(game, seat, "Grizzly Bears")).ToArray();
        var walkers = game.Players.Select(seat => (Permanent)Put(game, seat, "Jace Beleren")).ToArray();
        var protectsWalkers = words.Contains("planeswalkers", StringComparison.Ordinal)
            || words.Contains("permanents", StringComparison.Ordinal);
        var targeted = words.StartsWith("target creature", StringComparison.Ordinal)
            || words.Contains(", target creature", StringComparison.Ordinal);
        var chosen = (Permanent)Put(game, foe, "Wind Drake");
        var all = attackers.Append(chosen).ToArray();

        string Observe() => string.Join(",", from attacker in all
            from defender in game.Players.Cast<object>().Concat(walkers)
            select game.Services.Effects.ForbiddenAttack(attacker, defender) is not null ? "ban" : "free");

        var expected = string.Join(",", from attacker in all
            from defender in game.Players.Cast<object>().Concat(walkers)
            let protectedSeat = defender is Permanent permanent ? permanent.Controller : (Player)defender
            let matches = !targeted || attacker == chosen
            select matches && casters.Contains(protectedSeat!) && (defender is Player || protectsWalkers) ? "ban" : "free");
        return new(Observe, expected)
        {
            Chosen = [chosen],
            Then = () =>
            {
                if (words.StartsWith(ForbidAttackEffectFamily.UntilNext, StringComparison.Ordinal))
                    game.Services.Effects.ExpireEndOfTurn();
                return Task.CompletedTask;
            },
        };
    }
}
