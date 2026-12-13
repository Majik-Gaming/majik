using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class BlockingCapacityReplayTests
{
    [Fact]
    public async Task ReplayAtDamageDivisionRestoresEachSameNameAttackerBlockedByOneCreature()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Battlefield: ["Memnite", "Memnite", "Memnite"]), new Seat(Battlefield: ["Palace Guard"]));

        var table = Position();
        using var original = table.Facade;
        var guard = table.In(table.Bob, ZoneType.Battlefield, "Palace Guard").InstanceId;
        var attackers = table.Alice.Zones.Battlefield.GetCards().Select(c => c.InstanceId).ToArray();
        table.Attack.AddRange(attackers);
        table.Blocks.AddRange(attackers.Select(a => (guard, a)));
        GameSnapshot? checkpoint = null;
        var originalHits = ObserveDamage(original);
        table.DivisionAnswer = prompt =>
        {
            checkpoint = original.SaveSnapshot();
            return Divide(prompt, attackers[1]);
        };
        await table.RunAsync(_ => null, maxTurns: 1);
        table.Problems.Should().BeEmpty();
        checkpoint.Should().NotBeNull();

        var prompts = Channel.CreateUnbounded<PromptDto>();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(checkpoint))!;
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            onFacadeCreated: f => f.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restoredHits = ObserveDamage(restored);
        var restoredAttackers = restored.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().ToArray();
        var restoredGuard = (Permanent)restored.Bob.Zones.Battlefield.GetCards().Single();
        var combat = restored.Bob.Game!.Combat!;
        combat.AttackersBlockedBy(restoredGuard).Should().BeEquivalentTo(restoredAttackers);
        restoredAttackers.Should().OnlyContain(a => combat.IsBlocked(a));
        var fork = GameStateCloner.Clone(restored.Seats);
        using (fork.Players[0].Game!.EnterScope())
        {
            var forkCombat = fork.PlayerMap[restored.Bob].Game!.Combat!;
            var forkGuard = (Permanent)fork.CardMap[restoredGuard.InstanceId];
            var forkAttackers = restoredAttackers.Select(a => (Permanent)fork.CardMap[a.InstanceId]).ToArray();
            forkCombat.AttackersBlockedBy(forkGuard).Should().BeEquivalentTo(forkAttackers);
            forkAttackers.Should().OnlyContain(a => forkCombat.IsBlocked(a));
            var assignment = await CombatDamageAssignment.AssignAsync(
                forkAttackers.Select(a => new CombatDamageAssignment.AttackingCreature(
                    a, forkCombat.DefenderOf(a), forkCombat.BlockersOf(a), forkCombat.IsBlocked(a))).ToArray(),
                _ => true, defendingPlayerChooses: (choice, _) =>
                    Task.FromResult<IReadOnlyList<int>>(choice.Recipients.Select(r => ReferenceEquals(r.Target, forkAttackers[1]) ? 1 : 0).ToArray()),
                combat: forkCombat);
            assignment.Should().ContainSingle(hit => hit.Source == forkGuard && hit.Target == forkAttackers[1] && hit.Amount == 1);
        }
        PromptDto division;
        do { division = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (division.DamageDivisionView is not { Combat: true });
        division.DamageDivisionView!.Targets.Select(t => t.TargetId)
            .Should().BeEquivalentTo(restoredAttackers.Select(a => a.InstanceId));
        var middle = restoredAttackers[1].InstanceId;
        await restored.SubmitAsync(Divide(division, middle) with { PlayerId = division.PlayerId });
        _ = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        restored.Bob.LifeTotal.Should().Be(table.Bob.LifeTotal);
        restored.Bob.Zones.Battlefield.GetCards().Single().Name.Should().Be("Palace Guard");
        restored.Alice.Zones.Graveyard.GetCards().Should().ContainSingle(c => c.InstanceId == middle);
        restoredHits.Should().Equal(originalHits);

        static ChooseDamageDivisionCommand Divide(PromptDto prompt, Guid target) =>
            new(prompt.DamageDivisionView!.Targets.Select(t => new DamageDivisionAllocationDto(t.TargetId,
                t.TargetId == target ? 1 : 0)).ToArray());

        static List<(string Source, string? Target, int Amount)> ObserveDamage(GameFacade game)
        {
            var hits = new List<(string, string?, int)>();
            game.EventBus.Subscribe<CombatDamageDealtEvent>(e => hits.Add((e.Source.Name, e.Target?.Name, e.Amount)));
            return hits;
        }
    }

    [Fact]
    public async Task ReplayAtBlockersRestoresThePrintedAndResolvedPermissions()
    {
        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
            var definition = CardDefinition.Creature("Fixture Guard", "{1}", 2, 2)
                .WithAbility(RuleEffects.AdditionalBlocks(Selector.Source, 1));
            var guard = (Permanent)DefinitionBuild.Build(definition, table.Bob);
            guard.AddAbility(new ActivatedAbility(guard, table.Bob,
                effects: [Fx.Inline("Block two more this turn", () =>
                    table.Bob.Game!.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(guard, 2)))]));
            table.Facade.Place(table.Bob, guard, ZoneType.Battlefield);
            table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
            return table;
        }

        static long? Capacity(GameFacade game) => game.Bob.Game!.Services.Effects.BlockingCapacity(
            game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single());

        var table = Position();
        using var game = table.Facade;
        GameSnapshot? saved = null;
        long? atBlockers = null;
        table.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(DeclareBlockersCommand))) return;
            atBlockers = Capacity(game);
            saved = game.SaveSnapshot();
        };
        var activated = false;
        await table.RunAsync(_ => null, prompt =>
        {
            if (activated || prompt.LegalActions?.ActivatableAbilities.FirstOrDefault() is not { } offer) return null;
            activated = true;
            return new ActivateAbilityCommand(offer.PermanentInstanceId, offer.AbilityId);
        });
        table.Problems.Should().BeEmpty();
        atBlockers.Should().Be(4L);
        Capacity(game).Should().Be(2L);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Capacity(restored).Should().Be(4L);
    }
}
