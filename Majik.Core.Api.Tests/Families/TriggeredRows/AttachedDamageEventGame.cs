using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The attached creature's damage in the other shapes (CR 120.3, 510.2, 603.2): any damage, and damage to an
/// opponent. The hit is combat damage, which is damage; noncombat damage and a teammate are
/// <see cref="AttachedDamageTriggersInAGameTests"/>.</summary>
internal sealed class AttachedDamageEventGame : TriggerEventGame
{
    internal const string Equipped = "Whenever equipped creature deals damage to a player";
    internal const string Enchanted = "Whenever enchanted creature deals damage to a player";
    internal const string AnOpponent = "Whenever enchanted creature deals damage to an opponent";
    internal const string CombatToAnOpponent = "Whenever equipped creature deals combat damage to an opponent";

    internal override string Id => "attached-damage";
    internal override string? CannotChangeSource => "CR 201.5: the fixture is an attachment, and the hit identifies its bearer.";

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        words == JoinedInstructionGame.LifeThenReturn
            ? "CR 608.2b: the life gain with its optional return is proved for combat damage."
            : AttachedCombatDamageEventGame.MakesTokenCopies(then, words);

    internal override bool NamesPlayer(string head) => true;

    internal override string? NoCombatDamageAmount(string head) => null;
    internal override IReadOnlyList<string> Heads => [Equipped, Enchanted, AnOpponent, CombatToAnOpponent];

    internal override bool PlaysPrintedHead(string head) => base.PlaysPrintedHead(head)
        || head == "Whenever enchanted creature deals combat damage to an opponent";

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        AttachedCombatDamageEventGame.Hit(game, you, source, watch,
            noncombatAlsoTriggers: !head.Contains("combat damage", StringComparison.Ordinal));
}
