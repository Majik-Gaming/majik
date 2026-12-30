using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OrderedStepsSpellInAGameTests
{
    internal static async Task PlayPermanentRider(string name, PermanentRiderObservation printed, int seats, string? follow = null)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var target = (Permanent)game.Place(printed.Opposing ? game.Players[^1] : game.Alice, "Hill Giant");
        var bystander = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        printed.Prepare(target);
        var watch = printed.Watch(target);
        var other = new PermanentRiderObservation("~", false, 0, 0, [], null, 0).Watch(bystander);
        var card = await ScenarioKit.Cast(game, game.Alice, name, FaceCast.PoolMana(row.ManaCost), target);
        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(1, request.MaxTargets);
        Assert.Contains(target, request.LegalCandidates);
        var draws = game.Record<CardDrawnEvent>();
        var scry = game.Record<KeywordActionEvent>();
        await game.ResolveAsync();
        watch();
        if (follow == "Draw a card.") Assert.Same(game.Alice, Assert.Single(draws).Player);
        else if (follow is not null) Assert.Equal("scry " + follow["Scry ".Length..^1],
            Assert.Single(scry).Action.ToLowerInvariant() + " " + Assert.Single(scry).Amount);
        other();
        game.Services.Effects.ExpireEndOfTurn();
        Assert.All(printed.Keywords, keyword => Assert.False(target.HasEffectiveKeyword(keyword)));
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }
}
