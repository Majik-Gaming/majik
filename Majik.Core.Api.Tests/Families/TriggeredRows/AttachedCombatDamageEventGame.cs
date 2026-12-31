using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttachedCombatDamageEventGame : TriggerEventGame
{
    internal const string Equipped = "Whenever equipped creature deals combat damage to a player";
    internal const string Enchanted = "Whenever enchanted creature deals combat damage to a player";

    internal const string PlayerOrBattle = Equipped + " or battle";
    internal const string DefendingPlayer = "Whenever enchanted creature deals combat damage to defending player";

    internal override string Id => "attached-combat-damage";
    internal override string? CannotChangeSource => "CR 201.5: the fixture is an attachment, and the hit identifies its bearer.";

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        head != Equipped && words == JoinedInstructionGame.LifeThenReturn
            ? "CR 608.2b: the life gain with its optional return is proved for Equipment."
            : MakesTokenCopies(then, words);

    /// <summary>The attached events offer no copied token: the attachment is no creature and a copy could carry the
    /// event (CR 111.3, 707.2).</summary>
    internal static string? MakesTokenCopies(TriggerInstructionGame then, string words) =>
        then.Id == "token-copy" || words == "populate" || then.Id == "instead-if" && words.Contains("copy", StringComparison.Ordinal)
            ? "CR 707.2: no token copy is proved for an attached creature's damage."
            : null;

    internal override bool NamesPlayer(string head) => head != PlayerOrBattle;

    internal override string? NoCombatDamageAmount(string head) => null;
    internal override IReadOnlyList<string> Heads => [Equipped, Enchanted];

    internal override bool PlaysPrintedHead(string head) =>
        head is PlayerOrBattle or DefendingPlayer || base.PlaysPrintedHead(head);

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var defender = head == PlayerOrBattle
            ? await CombatDamageHits.Battle(game, you) : null;
        await Hit(game, you, source, watch, defender);
    }

    /// <summary>One attached creature and one without the attachment hit the same player: one trigger (CR 603.2).</summary>
    internal static async Task Hit(TestGame game, Player you, Permanent source, Func<Action<int>> watch,
        object? defender = null, bool noncombatAlsoTriggers = false)
    {
        var host = CombatDamageHits.Attacker(game, you, "", power: 5);
        source.AttachTo(host);
        var foe = InstructionGame.Opponent(game, you);
        using (game.Game.EnterScope())
            Assert.Equal(5, DamageFunnel.Deal(foe, 5, host, events: game.Services.EventBus));
        if (noncombatAlsoTriggers)
        {
            var check = watch();
            await game.ResolveAsync();
            check(1);
            return;
        }

        Assert.DoesNotContain(game.Services.Triggers.WaitingOrDelayed, trigger => trigger.Source == source);
        var other = Creature(game, you);
        other.ClearSummoningSickness();
        await CombatDamageHits.Attack(game, you, [host, other], 1, watch, defender);
    }
}
