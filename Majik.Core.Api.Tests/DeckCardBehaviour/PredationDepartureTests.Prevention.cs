using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class PredationDepartureTests
{
    public enum Pool
    {
        SharedExhausted,
        SharedPartial,
        CreatureExhausted,
    }

    [Theory]
    [InlineData(Pool.SharedExhausted, false)]
    [InlineData(Pool.SharedExhausted, true)]
    [InlineData(Pool.SharedPartial, false)]
    [InlineData(Pool.SharedPartial, true)]
    [InlineData(Pool.CreatureExhausted, false)]
    [InlineData(Pool.CreatureExhausted, true)]
    public async Task ACancelledFirstFightDoesNotAllocatePreventionForTheSurvivor(Pool pool, bool late)
    {
        var (table, baloth, result) = FinitePosition(pool);
        using var game = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, EzurisPredationInAGameTests.Predation);
        table.PreferTargets.Add(baloth.InstanceId);
        Task? departure = null;
        GameSnapshot? saved = null;
        Allocation? live = null;
        table.Observe = prompt =>
        {
            if (IsReplacementOrder(prompt))
                table.ModeAnswer = prompt.ModeOptions!.First(option => !option.Text.StartsWith("Furnace of Rath", StringComparison.Ordinal)).Index;
            if (saved is not null || !table.Bob.HasLost || !game.LiveStack.IsEmpty
                || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            live = result();
            saved = game.SaveSnapshot();
        };
        table.CancelPrompt = prompt =>
        {
            if (departure is not null) return false;
            var interrupt = late ? IsReplacementOrder(prompt) && prompt.PlayerId == table.Bob.Id
                : pool == Pool.CreatureExhausted ? IsPairing(prompt)
                : IsReplacementOrder(prompt) && prompt.PlayerId == table.Alice.Id;
            if (!interrupt) return false;
            departure = game.ConcedeAsync(table.Bob.Id);
            return true;
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));
        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.NotNull(saved);
        Func<Allocation>? rebuilt = null;
        using var replay = await Restore(saved, () =>
        {
            var (restored, _, measure) = FinitePosition(pool);
            rebuilt = measure;
            return restored.Facade;
        });
        Assert.Equal(live, rebuilt!());
        Assert.Equal(pool switch
        {
            Pool.SharedExhausted => new Allocation(0, ZoneType.Graveyard, 0, 2, 4, 1, 1),
            Pool.SharedPartial => new Allocation(0, ZoneType.Graveyard, 0, 2, 2, 1, 1),
            _ => new Allocation(2, ZoneType.Battlefield, 0, 2, 4, 1, 1),
        }, live);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelledFightDoesNotConsumeAOneShotShieldOrRunItsRider(bool late)
    {
        var (table, baloth, bus, outcome) = OneShotPosition();
        using var game = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, EzurisPredationInAGameTests.Predation);
        table.PreferTargets.Add(baloth.InstanceId);
        Task? departure = null;
        GameSnapshot? saved = null;
        OneShotOutcome? before = null;
        OneShotOutcome? after = null;
        int? dealt = null;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || (late
                    ? !IsReplacementOrder(prompt) || prompt.PlayerId != table.Bob.Id
                    : !IsPairing(prompt))) return false;
            departure = game.ConcedeAsync(table.Alice.Id);
            return true;
        };
        table.Observe = prompt =>
        {
            if (saved is not null || !table.Alice.HasLost || !game.LiveStack.IsEmpty
                || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            before = outcome();
            saved = game.SaveSnapshot();
            using var scope = game.Game.EnterScope();
            dealt = DamageFunnel.Deal(table.Carol, 3, baloth, bus: bus);
            after = outcome();
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), maxTurns: 2);
        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.NotNull(saved);
        Func<OneShotOutcome>? rebuilt = null;
        Permanent? source = null;
        ReplacementBus? rebuiltBus = null;
        using var replay = await Restore(saved, () =>
        {
            var (restored, fighter, replacements, measure) = OneShotPosition();
            source = fighter;
            rebuiltBus = replacements;
            rebuilt = measure;
            return restored.Facade;
        });
        Assert.Equal(before, rebuilt!());
        using (replay.Game.EnterScope())
            Assert.Equal(dealt, DamageFunnel.Deal(replay.Seats[2], 3, source, bus: rebuiltBus));
        Assert.Equal(after, rebuilt());
        Assert.Equal(new OneShotOutcome(20, 0, 0, 0), before);
        Assert.Equal(0, dealt);
        Assert.Equal(new OneShotOutcome(20, 3, 0, 0), after);
    }

    private static (LiveTable Table, Permanent Baloth, Func<Allocation> Observe) FinitePosition(Pool pool)
    {
        var creature = pool == Pool.CreatureExhausted;
        var extra = creature ? "Hill Giant" : "Furnace of Rath";
        var table = PreventionTable(extra);
        var baloth = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Leatherback Baloth");
        var bears = (Permanent)table.In(table.Carol, ZoneType.Battlefield, "Grizzly Bears");
        var bus = table.Facade.Game.Services.Replacements;
        bus.Register(new PreventNextNDamageToCreatureShield(baloth, 1));
        IFiniteDamagePrevention shield;
        Permanent? giant = null;
        if (creature)
        {
            giant = (Permanent)table.In(table.Alice, ZoneType.Battlefield, extra);
            bus.Register(new PreventNextNDamageToCreatureShield(baloth, 4));
            bus.Register(new LambdaReplacement<DamageIntent>(
                (hit, _) => hit.TargetCreature is { IsToken: true } && (hit.Source == bears || hit.Source == baloth),
                (hit, _) => hit with { TargetCreature = giant }));
            var personal = new PreventNextNDamageToCreatureShield(giant, 4);
            bus.Register(personal);
            shield = personal;
        }
        else
        {
            var shared = new PreventNextNDamageToAnyTargetShield(pool == Pool.SharedPartial ? 5 : 4);
            bus.Register(shared);
            shield = shared;
        }

        var fights = new List<KeywordActionEvent>();
        var damage = new List<DamageDealtEvent>();
        table.Facade.EventBus.Subscribe<KeywordActionEvent>(fights.Add);
        table.Facade.EventBus.Subscribe<DamageDealtEvent>(damage.Add);
        return (table, baloth, () => new(shield.RemainingPool, (giant ?? bears).Zone, giant?.MarkedDamage ?? 0,
            table.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken),
            damage.Where(hit => hit.TargetCard == bears).Sum(hit => hit.Amount), fights.Count, damage.Count));
    }

    private static (LiveTable Table, Permanent Baloth, ReplacementBus Bus, Func<OneShotOutcome> Observe) OneShotPosition()
    {
        var table = PreventionTable();
        var baloth = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Leatherback Baloth");
        var bus = table.Facade.Game.Services.Replacements;
        bus.Register(new PreventNextNDamageToCreatureShield(baloth, 1));
        bus.Register(new PreventNextNDamageToCreatureShield(baloth, 4));
        bus.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.Source == baloth && hit.TargetCreature is { IsToken: true },
            (hit, _) => hit with { TargetCreature = null, TargetPlayer = table.Carol }));
        var rider = 0;
        bus.Register(new PreventNextDamageFromChosenSourceShield(table.Carol, (amount, _) => rider += amount));
        var fights = new List<KeywordActionEvent>();
        var damage = new List<DamageDealtEvent>();
        table.Facade.EventBus.Subscribe<KeywordActionEvent>(fights.Add);
        table.Facade.EventBus.Subscribe<DamageDealtEvent>(damage.Add);
        return (table, baloth, bus, () => new(table.Carol.LifeTotal, rider, fights.Count, damage.Count));
    }

    private static LiveTable PreventionTable(params string[] extra)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(348921392));
        var table = LiveTable.Create(
            new Seat(Hand: [EzurisPredationInAGameTests.Predation], Battlefield: [.. Enumerable.Repeat("Forest", 8), .. extra]),
            new Seat(Battlefield: ["Leatherback Baloth"]), new Seat(Battlefield: ["Grizzly Bears"]));
        table.KeepOpeningHands = true;
        return table;
    }

    private static Task<GameFacade> Restore(GameSnapshot saved, Func<GameFacade> position) =>
        GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!, position)
            .WaitAsync(HangGuard.Bound);

    private sealed record Allocation(int Left, ZoneType Zone, int Marked, int Beasts, int DamageToBears, int Fights, int Hits);
    private sealed record OneShotOutcome(int Life, int Rider, int Fights, int Hits);
}
