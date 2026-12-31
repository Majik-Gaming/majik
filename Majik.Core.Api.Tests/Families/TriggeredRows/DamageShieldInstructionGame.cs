using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DamageShieldInstructionGame : TriggerInstructionGame
{
    private readonly ConditionalWeakTable<TestGame, object> _chosen = [];
    private readonly ConditionalWeakTable<TestGame, Action> _afterCombat = [];

    internal override string Id => DamageShieldWords.Row;
    internal override IReadOnlyList<string> Words =>
        [DamageShieldWords.Example, "prevent the next 1 damage that would be dealt to you this turn"];

    internal override bool IsControllerOnlyInstruction(string words) => DamageShieldWords.Read(words)?.Subject == "you";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (DamageShieldWords.Read(words)?.Arrange(game, you) is not { } target) return;
        _chosen.AddOrUpdate(game, target);
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([target]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        _chosen.TryGetValue(game, out var target);
        return DamageShieldWords.Read(words)!.Watch(game, you, source, target);
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        var verifyShield = Watch(game, you, source, words);
        if (at is not (AnyAttackEventGame or YouAttackEventGame) || game.Context(you).Combat is not { } combat)
            return verifyShield;
        var printed = DamageShieldWords.Read(words)!;
        _chosen.TryGetValue(game, out var target);
        var recipient = printed.HasTarget ? target as Player : printed.Subject == "you" ? you : null;
        if (recipient is null) return verifyShield;
        var attackers = combat.AttackingCreatures().Where(attacker => ReferenceEquals(combat.DefenderOf(attacker), recipient)).ToArray();
        if (attackers.Length == 0) return verifyShield;
        var assigned = attackers.Sum(attacker => attacker.CombatDamagePower());
        var dealt = game.Record<CombatDamageDealtEvent>();
        return times =>
        {
            verifyShield(times);
            if (times > 0)
                foreach (var attacker in attackers) game.Script(recipient).QueueX(attacker.CombatDamagePower());
            var prevented = Math.Min(assigned, times * printed.Pool(game, you, source));
            _afterCombat.AddOrUpdate(game, () => Assert.Equal(assigned - prevented,
                dealt.Where(damage => damage.TargetPlayer == recipient && attackers.Any(attacker => attacker == damage.SourceCard))
                    .Sum(damage => damage.Amount)));
        };
    }

    internal override Task Finish(TestGame game, Player you)
    {
        if (_afterCombat.TryGetValue(game, out var verify)) verify();
        return Task.CompletedTask;
    }
}
