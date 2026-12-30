using System.Globalization;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Zones;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OrderedStepsSpellInAGameTests
{
    internal static (PermanentRiderObservation Rider, int? Scry)? ReadPermanentRiderSpell(string line)
    {
        const string scry = ". Scry ";
        var join = line.LastIndexOf(scry, StringComparison.Ordinal);
        if (join > 0 && line.EndsWith('.')
            && int.TryParse(line.AsSpan((join + scry.Length)..^1), NumberStyles.None, CultureInfo.InvariantCulture,
                out var amount) && amount > 0
            && PermanentRiderObservation.Read(line[..join]) is { } rider)
            return (rider, amount);
        return PermanentRiderObservation.Read(line) is { } plain ? (plain, null) : null;
    }

    internal static async Task PlayPermanentRider(string name, PermanentRiderObservation printed, int seats, int? scry = null)
    {
        await PlayPermanentRider(name, printed, seats, scry, RiderScene.Normal);
        if (scry is not null || printed.TargetsCreature)
            await PlayPermanentRider(name, printed, seats, scry, RiderScene.Leaves);
        if (!printed.TargetsCreature || scry is not null) return;
        await PlayPermanentRider(name, printed, seats, scry, RiderScene.Reentered);
        await PlayPermanentRider(name, printed, seats, scry, RiderScene.Redirected);
        await PlayPermanentRider(name, printed, seats, scry, RiderScene.Copied);
        if (printed.Tapped == false) await PlayPermanentRider(name, printed, seats, scry, RiderScene.Untapped);
        if (printed.Counter is { } counter && CounterRules.Keyword(counter) is not null)
            await PlayPermanentRider(name, printed, seats, scry, RiderScene.LosesAbilities);
        if (printed.OwnCreature) await PlayPermanentRider(name, printed, seats, scry, RiderScene.ControlChanges);
    }

    private enum RiderScene { Normal, Leaves, Reentered, Redirected, Copied, Untapped, LosesAbilities, ControlChanges }

    private static async Task PlayPermanentRider(string name, PermanentRiderObservation printed, int seats, int? scry, RiderScene scene)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var foe = game.Players[^1];
        var first = (Permanent)game.Place(printed.Opposing ? foe : game.Alice,
            scene == RiderScene.LosesAbilities ? "Storm Crow" : "Hill Giant");
        var bystander = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var opposing = printed.TargetsCreature ? (Permanent)game.Place(foe, "Hill Giant") : null;
        var target = scene switch
        {
            RiderScene.Redirected => (Permanent)game.Place(printed.OwnCreature ? game.Alice : foe, "Spellskite"),
            RiderScene.Copied => printed.OwnCreature ? bystander : opposing!,
            _ => first,
        };
        var originalSize = (target.GetEffectivePower(), target.GetEffectiveToughness());
        var keyword = printed.Counter is { } counter ? CounterRules.Keyword(counter) : null;
        if (scene != RiderScene.Untapped) printed.Prepare(target);
        if (target != first) printed.Prepare(first);
        // CR 613.7: a keyword counter placed after the loss of abilities still grants its ability.
        if (scene == RiderScene.LosesAbilities)
        {
            Assert.True(target.HasEffectiveKeyword("Flying"));
            game.Services.Effects.Register(AbilityEffects.LoseAll(target));
            Assert.False(target.HasEffectiveKeyword("Flying"));
        }
        var unchanged = new PermanentRiderObservation("~", null, 0, 0, [], printed.Counter, 0);
        var watchOthers = new[] { first, bystander, opposing }.OfType<Permanent>()
            .Where(permanent => permanent != target)
            .Select(permanent => (Check: unchanged.Watch(permanent), Permanent: permanent, WasTapped: permanent.IsTapped)).ToArray();
        var watch = printed.Watch(target);
        var card = await ScenarioKit.Cast(game, game.Alice, name, FaceCast.PoolMana(row.ManaCost), first);
        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(1, request.MaxTargets);
        Assert.Contains(first, request.LegalCandidates);
        if (printed.Opposing) Assert.DoesNotContain(bystander, request.LegalCandidates);
        if (opposing is not null) Assert.Equal(!printed.OwnCreature, request.LegalCandidates.Contains(opposing));
        if (scene == RiderScene.Redirected)
        {
            var onStack = Assert.IsType<Spell>(game.Services.Stack.Top);
            var redirector = target.Controller!;
            game.AddMana(redirector, "U");
            Assert.True(await game.ActivateAsync(redirector, Assert.Single(target.Abilities.OfType<IActivatedAbility>()), onStack));
        }

        // CR 608.2b–c: the scry sees the permanent after the first two steps,
        // and the spell does none of them if its only target has left.
        var scries = game.Record<KeywordActionEvent>();
        (bool Tapped, int Power, int Toughness, int Counters)? atScry = null;
        (bool Tapped, int Power, int Toughness, int Counters) State() =>
            (target.IsTapped, target.GetEffectivePower(), target.GetEffectiveToughness(),
                printed.Counter is { } kind ? target.Counters.Count(kind) : 0);
        if (scry is not null)
            game.Services.EventBus.Subscribe<CardRevealedEvent>(look =>
            {
                if (look is { From: ZoneType.Library, Reason: "Scry" }) atScry ??= State();
            });
        if (scene is RiderScene.Leaves or RiderScene.Reentered)
            ScenarioKit.Leave(game, target, ZoneType.Exile);
        if (scene == RiderScene.Reentered)
        {
            // CR 400.7: returning before resolution does not make the old target legal again.
            game.MoveOntoBattlefield(game.Alice, target);
            printed.Prepare(target);
        }
        if (scene == RiderScene.ControlChanges) game.Services.Effects.Register(ControlEffects.Gain(target, foe));
        if (scene == RiderScene.Copied)
        {
            // CR 707.10c: the original keeps its illegal target. Every step of the copy can still reach its new one.
            ScenarioKit.Leave(game, first, ZoneType.Exile);
            game.Script(game.Alice).QueueYesNo(true);
            await ScenarioKit.CopyAndResolve(game, game.Alice, [target]);
        }
        else await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        foreach (var (check, permanent, wasTapped) in watchOthers)
        {
            if (scene == RiderScene.Copied && permanent == first)
            {
                if (printed.Counter is { } kind) Assert.Equal(0, first.Counters.Count(kind));
                continue;
            }
            check();
            Assert.Equal(wasTapped, permanent.IsTapped);
            Assert.All(printed.Keywords, granted => Assert.False(permanent.HasEffectiveKeyword(granted)));
        }

        if (scene is RiderScene.Leaves or RiderScene.Reentered or RiderScene.ControlChanges)
        {
            Assert.Null(atScry);
            Assert.Empty(scries);
            if (printed.Counter is { } kind) Assert.Equal(0, target.Counters.Count(kind));
            if (scene != RiderScene.Leaves)
            {
                Assert.Same(scene == RiderScene.ControlChanges ? foe : game.Alice, target.Controller);
                Assert.Equal(originalSize, (target.GetEffectivePower(), target.GetEffectiveToughness()));
                Assert.All(printed.Keywords, granted => Assert.False(target.HasEffectiveKeyword(granted)));
                if (printed.Tapped is { } tap) Assert.Equal(!tap, target.IsTapped);
            }
            return;
        }

        watch();
        if (scry is { } amount)
        {
            var action = Assert.Single(scries);
            Assert.Equal("scry", action.Action.ToLowerInvariant());
            Assert.Equal(amount, action.Amount);
            Assert.Equal(amount, action.Objects.Count);
            Assert.Same(game.Alice, action.Player);
            Assert.Equal(State(), atScry);
        }

        game.Services.Effects.ExpireEndOfTurn();
        Assert.All(printed.Keywords, granted => Assert.False(target.HasEffectiveKeyword(granted)));
        var size = PermanentRiderObservation.SizeChange(printed.Counter, printed.Counters);
        Assert.Equal((originalSize.Item1 + size, originalSize.Item2 + size),
            (target.GetEffectivePower(), target.GetEffectiveToughness()));
        if (keyword is not null) Assert.True(target.HasEffectiveKeyword(keyword));
    }
}
