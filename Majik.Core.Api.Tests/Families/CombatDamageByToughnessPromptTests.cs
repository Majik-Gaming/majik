
using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CombatDamageByToughnessPromptTests
{
    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(true, 1, false)]
    [InlineData(true, 1, true)]
    public async Task TrampleSplitsToughnessAndLifelinkCountsWhatWasDealt(bool deathtouch, int minimum, bool preventPlayerDamage)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Belligerent Brontodon", "Memnite"]),
            new Seat(Battlefield: ["Grizzly Bears", "Forest"]));
        using var facade = table.Facade;
        var attacker = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Memnite");
        var blocker = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var services = facade.Game.Services;
        var effects = services.Effects;
        if (preventPlayerDamage)
        {
            var shieldSource = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Forest");
            services.Replacements.Register<DamageIntent>(new PreventAllDamageToPlayerShield(shieldSource));
        }
        effects.Register(PtEffects.BecomesPt(attacker, 0, 5));
        effects.Register(AbilityEffects.Grant(attacker, "Trample"));
        effects.Register(AbilityEffects.Grant(attacker, "Lifelink"));
        if (deathtouch) effects.Register(AbilityEffects.Grant(attacker, "Deathtouch"));
        table.Attack.Add(attacker.InstanceId);
        table.Blocks.Add((blocker.InstanceId, attacker.InstanceId));
        table.DivisionAnswer = prompt =>
        {
            if (prompt.DamageDivisionView is not { Combat: true } division) return null;
            Assert.Equal(5, division.TotalDamage);
            Assert.Equal(minimum, division.Targets.Single(t => t.TargetId == blocker.InstanceId).MinimumAmount);
            return new ChooseDamageDivisionCommand([
                new(blocker.InstanceId, minimum), new(table.Bob.Id, 5 - minimum)]);
        };
        var damage = new List<CombatDamageDealtEvent>();
        table.Facade.EventBus.Subscribe<CombatDamageDealtEvent>(damage.Add);

        await table.RunAsync(_ => null, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Single(table.Prompts, p => p.DamageDivisionView is { Combat: true });
        var playerDamage = preventPlayerDamage ? 0 : 5 - minimum;
        Assert.Equal(20 - playerDamage, table.Bob.LifeTotal);
        Assert.Equal(20 + minimum + playerDamage, table.Alice.LifeTotal);
        Assert.Equal(2, Assert.Single(damage, e => e.SourceCard == blocker).Amount);
        var attack = table.Prompts.First(p => p.AttackOptions is not null);
        Assert.Equal(5, attack.AttackOptions!.Single(a => a.AttackerId == attacker.InstanceId).UnblockedCombatDamage);
        var block = table.Prompts.First(p => p.AttackerBlockRules is not null);
        Assert.Equal(5, Assert.Single(block.AttackerBlockRules!).UnblockedCombatDamage);
        Assert.Equal(0, attacker.GetEffectivePower());
    }

    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 5)]
    public async Task BothDeclarationEstimatesUseCurrentDoubleStrikeAndPreserveAnExplicitZero(
        bool losesAbilities, int expectedDamage)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Ornithopter", "Memnite"]),
            new Seat(Battlefield: ["Forest"]));
        var attacker = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Ornithopter");
        var zero = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Memnite");
        var effects = table.Facade.Game.Services.Effects;
        effects.Register(PtEffects.BecomesPt(attacker, 0, 5));
        effects.Register(AbilityEffects.Grant(attacker, "Double strike"));
        effects.Register(RuleEffects.AssignsByToughnessThisTurn(attacker));
        effects.Register(PtEffects.BecomesPt(zero, 0, 1));
        if (losesAbilities) effects.Register(AbilityEffects.LoseAll(attacker));
        Assert.Equal(expectedDamage, OpponentThreat.AttackDamage(attacker));
        table.Attack.Add(attacker.InstanceId);
        table.Attack.Add(zero.InstanceId);

        await table.RunAsync(_ => null, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal(20 - expectedDamage, table.Bob.LifeTotal);
        var attack = table.Prompts.First(p => p.AttackOptions is not null);
        var block = table.Prompts.First(p => p.AttackerBlockRules is not null);
        Assert.Equal(expectedDamage, attack.AttackOptions!.Single(a => a.AttackerId == attacker.InstanceId).UnblockedCombatDamage);
        Assert.Equal(0, attack.AttackOptions!.Single(a => a.AttackerId == zero.InstanceId).UnblockedCombatDamage);
        Assert.Equal(expectedDamage, block.AttackerBlockRules!.Single(a => a.AttackerId == attacker.InstanceId).UnblockedCombatDamage);
        Assert.Equal(0, block.AttackerBlockRules!.Single(a => a.AttackerId == zero.InstanceId).UnblockedCombatDamage);
    }

    [Fact]
    public void OlderDeclarationRowsOmitTheOptionalEstimateAndZeroRemainsPresent()
    {
        var attack = new AttackOptionDto(Guid.Empty, [], false, false);
        var block = new AttackerBlockRuleDto(Guid.Empty, 1, false);
        Assert.DoesNotContain(nameof(AttackOptionDto.UnblockedCombatDamage), JsonSerializer.Serialize(attack), StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(AttackerBlockRuleDto.UnblockedCombatDamage), JsonSerializer.Serialize(block), StringComparison.Ordinal);
        Assert.Equal(0, JsonSerializer.Deserialize<AttackOptionDto>(
            JsonSerializer.Serialize(attack with { UnblockedCombatDamage = 0 }))!.UnblockedCombatDamage);
        Assert.Equal(0, JsonSerializer.Deserialize<AttackerBlockRuleDto>(
            JsonSerializer.Serialize(block with { UnblockedCombatDamage = 0 }))!.UnblockedCombatDamage);
    }
}
