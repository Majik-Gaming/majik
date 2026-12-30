using System.Globalization;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Zones;
using Xunit;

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
        await PlayPermanentRider(name, printed, seats, scry, leaves: false);
        if (scry is not null) await PlayPermanentRider(name, printed, seats, scry, leaves: true);
    }

    private static async Task PlayPermanentRider(string name, PermanentRiderObservation printed, int seats, int? scry, bool leaves)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var target = (Permanent)game.Place(printed.Opposing ? game.Players[^1] : game.Alice, "Hill Giant");
        var bystander = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var originalSize = (target.GetEffectivePower(), target.GetEffectiveToughness());
        var keyword = printed.Counter is { } counter ? CounterRules.Keyword(counter) : null;
        printed.Prepare(target);
        var watch = printed.Watch(target);
        var other = new PermanentRiderObservation("~", false, 0, 0, [], null, 0).Watch(bystander);
        var card = await ScenarioKit.Cast(game, game.Alice, name, FaceCast.PoolMana(row.ManaCost), target);
        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(1, request.MaxTargets);
        Assert.Contains(target, request.LegalCandidates);
        if (printed.Opposing) Assert.DoesNotContain(bystander, request.LegalCandidates);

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
        if (leaves) ScenarioKit.Leave(game, target, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        other();

        if (leaves)
        {
            Assert.Null(atScry);
            Assert.Empty(scries);
            if (printed.Counter is { } kind) Assert.Equal(0, target.Counters.Count(kind));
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
