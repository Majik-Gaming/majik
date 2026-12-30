using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DamageDealtSelfEventGame : TriggerEventGame
{
    internal const string Head = "Whenever this creature deals damage";
    internal const string CombatHead = "Whenever this creature deals combat damage";
    internal override string Id => "self-damage-dealt";
    internal override IReadOnlyList<string> Heads => [Head, CombatHead];
    internal override bool ItNamesSource => true;
    internal override string? NoDamageAmount(string head) => null;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        head == Head && then is DamageInstructionGame or SeparateTargetDamageInstructionGame
            ? "CR 104.4b: the output would deal damage again." : null;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var foe = game.Players[^1];
        var other = Creature(game, you);
        var victim = Creature(game, foe);
        var combat = head == CombatHead;
        DamageFunnel.Deal(foe, 1, other, combat);
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(victim, 1, source, combat);
            DamageFunnel.Deal(foe, 2, source, combat);
        }

        var firing = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>(),
            firing => firing.Source == source);
        Assert.Equal(3, firing.TriggeringAmount);
        var check = watch();
        await game.ResolveAsync();
        check(1);
    }
}
