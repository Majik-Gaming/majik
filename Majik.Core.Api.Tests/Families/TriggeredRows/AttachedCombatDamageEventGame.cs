using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttachedCombatDamageEventGame : TriggerEventGame
{
    internal const string Equipped = "Whenever equipped creature deals combat damage to a player";
    internal const string Enchanted = "Whenever enchanted creature deals combat damage to a player";

    internal override string Id => "attached-combat-damage";
    internal override string? CannotChangeSource => "CR 201.5: the fixture is an attachment, and the hit identifies its bearer.";

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is OptionalTopRevealLifeLossInstructionGame or SearchInstructionGame || then.MakesDamageCountedTokens(words)
            || head == Equipped && words == JoinedInstructionGame.LifeThenReturn
            || then is JoinedInstructionGame && JoinedInstructionGame.OnlyController(words)
            ? null : "CR 120.4b, 301.5f, 510.2: the attached hit is proved with counted tokens, top-card reveal, search, or life gain and optional return for Equipment.";

    internal override bool NamesPlayer(string head) => true;

    internal override string? NoCombatDamageAmount(string head) => null;
    internal override IReadOnlyList<string> Heads => [Equipped, Enchanted];

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var host = Creature(game, you);
        var other = Creature(game, you);
        host.ClearSummoningSickness();
        other.ClearSummoningSickness();
        source.AttachTo(host);
        return CombatDamageHits.Attack(game, you, [host, other], 1, watch);
    }
}
