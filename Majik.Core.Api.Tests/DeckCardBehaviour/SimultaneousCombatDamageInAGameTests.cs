using Majik.Core.Api.Commands;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class SimultaneousCombatDamageInAGameTests
{
    [Fact]
    public async Task PreventionRiderSeesAllTheDamageBeforeStateBasedActions()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Runeclaw Bear", "Silvercoat Lion"]),
            new Seat(), new Seat(Battlefield: ["Hill Giant"]));
        using var facade = table.Facade;
        var shielded = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var blocked = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Runeclaw Bear");
        var unblocked = table.In(table.Alice, ZoneType.Battlefield, "Silvercoat Lion");
        var blocker = (Permanent)table.In(table.Carol, ZoneType.Battlefield, "Hill Giant");
        table.AttackAnswer = _ => new([
            new(shielded.InstanceId, table.Bob.Id),
            new(blocked.InstanceId, table.Carol.Id),
            new(unblocked.InstanceId, table.Carol.Id)]);
        table.Blocks.Add((blocker.InstanceId, blocked.InstanceId));

        var hits = new List<CombatDamageDealtEvent>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);
        var rider = new List<(int Prevented, int Life, int Attacker, int Blocker, int Hits, bool BeforeSba)>();
        facade.Replacements.Register(new PreventNextDamageFromChosenSourceShield(table.Bob, (amount, _) =>
        {
            rider.Add((amount, table.Carol.LifeTotal, blocked.MarkedDamage, blocker.MarkedDamage, hits.Count,
                blocked.IsPresentOnBattlefield));
            table.Bob.GainLife(amount);
        }));

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal((2, 18, 3, 2, 3, true), Assert.Single(rider));
        Assert.Equal(22, table.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, blocked.Zone);
    }

    [Fact]
    public async Task OrderingReplacementsForALaterHitSeesThePositionBeforeDamage()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Runeclaw Bear", "Silvercoat Lion"]),
            new Seat(Battlefield: ["Wall of Stone"]));
        using var facade = table.Facade;
        var blocked = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var first = table.In(table.Alice, ZoneType.Battlefield, "Runeclaw Bear");
        var last = table.In(table.Alice, ZoneType.Battlefield, "Silvercoat Lion");
        var wall = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Wall of Stone");
        table.Attack.AddRange([blocked.InstanceId, first.InstanceId, last.InstanceId]);
        table.Blocks.Add((wall.InstanceId, blocked.InstanceId));
        bool Applies(DamageIntent intent) => intent.IsCombatDamage && intent.Source == last;
        facade.Replacements.Register(new DamageDoubleReplacement(Applies));
        facade.Replacements.Register(new DamageIncreaseReplacement(Applies, 1));

        var hits = new List<CombatDamageDealtEvent>();
        var lifeChanges = new List<LifeChangedEvent>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);
        facade.EventBus.Subscribe<LifeChangedEvent>(lifeChanges.Add);
        var logEntries = 0;
        using var log = facade.Subscribe(entry =>
        {
            if (entry.Type is nameof(CombatDamageDealtEvent) or nameof(LifeChangedEvent)) logEntries++;
        });
        var observations = new List<(Guid Player, int Life, int Marked, int Hits, int LifeChanges, int LogEntries)>();
        table.Observe = prompt =>
        {
            if (facade.CurrentPhase == StepStateType.CombatDamage && prompt.ModeOptions?.Count == 2)
                observations.Add((prompt.PlayerId, table.Bob.LifeTotal, wall.MarkedDamage, hits.Count, lifeChanges.Count, logEntries));
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal((table.Bob.Id, 20, 0, 0, 0, 0), Assert.Single(observations));
        Assert.Equal([2, 2, 5], hits.Select(hit => hit.Amount));
        Assert.Equal(13, table.Bob.LifeTotal);
    }

    [Fact]
    public async Task BothHitsCheckTheSameLifeTotalForADamageReplacement()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Runeclaw Bear"]), new Seat());
        using var facade = table.Facade;
        table.Bob.LoseLife(8);
        table.Attack.AddRange(table.Alice.Zones.Battlefield.GetCards().Select(card => card.InstanceId));
        var lifeTotals = new List<int>();
        facade.Replacements.Register(new DamageDoubleReplacement(intent =>
        {
            if (!intent.IsCombatDamage || intent.TargetPlayer != table.Bob) return false;
            lifeTotals.Add(table.Bob.LifeTotal);
            return table.Bob.LifeTotal <= 10;
        }));

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(8, table.Bob.LifeTotal);
        Assert.NotEmpty(lifeTotals);
        Assert.All(lifeTotals, total => Assert.Equal(12, total));
    }

    [Theory]
    [InlineData("Kindled Fury", "Mountain", 3)]
    [InlineData("Dress Down", "Island", 2)]
    public async Task FirstStrikeEligibilityComesFromTheFirstStep(string spell, string land, int regularDamage)
    {
        var table = LiveTable.Create(new Seat(Hand: [spell], Battlefield: ["Youthful Knight", "Grizzly Bears", land, land]),
            new Seat());
        using var facade = table.Facade;
        var knight = table.In(table.Alice, ZoneType.Battlefield, "Youthful Knight");
        var bears = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        table.Attack.AddRange([knight.InstanceId, bears.InstanceId]);
        table.PreferTargets.Add(bears.InstanceId);
        var hits = new List<CombatDamageDealtEvent>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);

        await table.RunAsync(table.InStep(StepStateType.CombatDamage, () =>
        {
            Assert.True(Assert.Single(hits).IsFirstStrike);
            return LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, spell));
        }));

        Assert.Empty(table.Problems);
        Assert.Equal([(knight.InstanceId, 2, true), (bears.InstanceId, regularDamage, false)],
            hits.Select(hit => (hit.Source.InstanceId, hit.Amount, hit.IsFirstStrike)));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task AProtectedBlockerKeepsItsTrampleShare(bool unpreventable, bool survives)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Ball Lightning"]),
            new Seat(Battlefield: ["Kor Firewalker", "Grizzly Bears"]));
        using var facade = table.Facade;
        var attacker = table.In(table.Alice, ZoneType.Battlefield, "Ball Lightning");
        var protectedBlocker = table.In(table.Bob, ZoneType.Battlefield, "Kor Firewalker");
        var blocker = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.Attack.Add(attacker.InstanceId);
        table.Blocks.AddRange([(protectedBlocker.InstanceId, attacker.InstanceId), (blocker.InstanceId, attacker.InstanceId)]);
        if (unpreventable) DamageFunnel.DamageCantBePreventedThisTurn(facade.Replacements);
        var hits = new List<CombatDamageDealtEvent>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(18, table.Bob.LifeTotal);
        Assert.Equal(survives, protectedBlocker.Zone == ZoneType.Battlefield);
        Assert.Equal(ZoneType.Graveyard, blocker.Zone);
        Assert.Equal(2, Assert.Single(hits, h => h.TargetPlayer == table.Bob).Amount);
        Assert.Equal(unpreventable, hits.Any(h => h.TargetCard == protectedBlocker));
    }

    [Fact]
    public async Task ABorrowedAttackerDealsNothingWhenItsControllerLeavesAtTheQuestion()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Act of Treason"], Battlefield: ["Mountain", "Mountain", "Mountain"]),
            new Seat(), new Seat(Battlefield: ["Child of Night"]));
        using var facade = table.Facade;
        var lifelinker = table.In(table.Carol, ZoneType.Battlefield, "Child of Night");
        table.PreferTargets.Add(lifelinker.InstanceId);
        table.AttackAnswer = _ => new([new(lifelinker.InstanceId, table.Bob.Id)]);
        facade.Replacements.Register(new DamageDoubleReplacement(static intent => intent.IsCombatDamage));
        facade.Replacements.Register(new DamageIncreaseReplacement(static intent => intent.IsCombatDamage, 1));
        var hits = new List<CombatDamageDealtEvent>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);
        Task? departure = null;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || facade.CurrentPhase != StepStateType.CombatDamage || prompt.ModeOptions?.Count != 2) return false;
            Assert.Same(table.Alice, lifelinker.Controller);
            departure = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Act of Treason"))));

        // CR 800.4a, 506.4 — the effect that gave Alice control ends, and the creature leaves combat.
        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        Assert.Same(table.Carol, lifelinker.Controller);
        Assert.Empty(hits);
        Assert.Equal((20, 20), (table.Bob.LifeTotal, table.Carol.LifeTotal));
    }

    [Fact]
    public async Task AFiniteShieldSpendsOnlyItsPoolAcrossTheStep()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Runeclaw Bear"]), new Seat());
        using var facade = table.Facade;
        table.Attack.AddRange(table.Alice.Zones.Battlefield.GetCards().Select(card => card.InstanceId));
        var shield = new PreventNextNDamageToAnyTargetShield(3);
        facade.Replacements.Register(shield);
        var hits = new List<CombatDamageDealtEvent>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(0, shield.RemainingPool);
        Assert.Equal(1, Assert.Single(hits).Amount);
        Assert.Equal(19, table.Bob.LifeTotal);
    }

    [Fact(Skip = "Blocked by https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=351947233")]
    public async Task TheShieldedPlayerChoosesWhichSourcesSpendThePool()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Runeclaw Bear"]), new Seat());
        using var facade = table.Facade;
        var first = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var second = table.In(table.Alice, ZoneType.Battlefield, "Runeclaw Bear");
        table.Attack.AddRange([first.InstanceId, second.InstanceId]);
        facade.Replacements.Register(new PreventNextNDamageToAnyTargetShield(3));
        table.ModeAnswer = 1; // CR 615.7 — prevent both points from the second source, then one from the first.
        var hits = new List<CombatDamageDealtEvent>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Contains(table.Prompts, p => p.PlayerId == table.Bob.Id && p.ModeOptions?.Count == 2);
        var hit = Assert.Single(hits);
        Assert.Same(first, hit.Source);
        Assert.Equal(1, hit.Amount);
    }
}
