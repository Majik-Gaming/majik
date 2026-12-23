using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the prevent-combat-damage row: after the spell, its opponent attacks and is blocked, and no combat
/// damage is dealt to a player or a creature (CR 510.2, 615.1).</summary>
internal sealed class PreventCombatDamageSpellGame : BoardSpellGame
{
    internal override string Row => "prevent-combat-damage";
    internal override string Words => "prevent all combat damage that would be dealt this turn";
    internal override IEnumerable<string> OtherWords =>
        ["prevent all damage that would be dealt this turn", "prevent all combat damage that would be dealt to you this turn"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var me = casters[0];
        var attacker = (Permanent)Put(game, foe, "Hill Giant");
        var unblocked = (Permanent)Put(game, foe, "Grizzly Bears");
        Permanent blocker = null!;
        var life = me.LifeTotal;
        var dealt = -1;
        return new(() => $"{dealt} {me.LifeTotal} {blocker.Zone}", $"0 {life} {Majik.Core.Zones.ZoneType.Battlefield}")
        {
            Then = async () =>
            {
                // Put here, so that convoke cannot have tapped it.
                blocker = (Permanent)Put(game, me, "Elite Vanguard");
                var fought = await KeywordLines.Fight(game, foe, me, [attacker, unblocked], (blocker, attacker));
                dealt = fought.DealtBy(attacker, blocker) + fought.DealtBy(unblocked, me) + fought.DealtBy(blocker, attacker);
            },
        };
    }
}
