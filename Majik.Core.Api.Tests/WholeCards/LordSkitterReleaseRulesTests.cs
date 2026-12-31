using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class LordSkitterReleaseRulesTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyAnotherRatOfHisControllerOffersAnOptionalOpponentGraveyardTarget(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var own = game.Place(you, "Forest", ZoneType.Graveyard);
        var opposing = game.Place(foe, "Forest", ZoneType.Graveyard);
        var lord = (Permanent)await game.EnterAsync(you, "Lord Skitter, Sewer King");
        Assert.Equal("{2}{B}", lord.ManaCost);
        Assert.True(lord.HasType(CardType.Creature));
        Assert.True(lord.HasSupertype(CardSupertype.Legendary));
        Assert.True(lord.HasSubtype(CardSubtype.Rat));
        Assert.True(lord.HasSubtype(CardSubtype.Noble));
        Assert.Equal((3, 3), (lord.GetEffectivePower(), lord.GetEffectiveToughness()));
        Assert.Same(you, lord.Owner);
        Assert.Same(you, lord.Controller);

        await game.EnterAsync(you, "Grizzly Bears");
        await game.EnterAsync(foe, "Muck Rats");
        await game.ResolveAsync();
        Assert.Empty(game.Script(you).TargetRequestsSeen);
        Assert.Equal(ZoneType.Graveyard, opposing.Zone);

        game.Script(you).QueueTargets([]);
        await game.EnterAsync(you, "Muck Rats");
        await game.ResolveAsync();
        var request = Assert.Single(game.Script(you).TargetRequestsSeen);
        Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
        Assert.Equal(new object[] { opposing }, request.LegalCandidates);
        Assert.Equal(ZoneType.Graveyard, opposing.Zone);

        game.Script(you).QueueTargets([opposing]);
        await game.EnterAsync(you, "Muck Rats");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, opposing.Zone);
        Assert.Equal(ZoneType.Graveyard, own.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AtHisControllersCombatHisBlackRatEntersAndCannotBlock(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var opposing = game.Place(foe, "Forest", ZoneType.Graveyard);
        var challenger = (Permanent)game.Place(foe, "Grizzly Bears");
        var lord = (Permanent)await game.EnterAsync(you, "Lord Skitter, Sewer King");
        await game.ResolveAsync();
        Assert.Empty(Tokens());

        await game.RunTurnAsync(foe);
        Assert.Empty(Tokens());
        game.Script(you).QueueTargets([opposing]);
        await game.RunTurnAsync(you);
        var rat = Assert.Single(Tokens());
        Assert.Same(you, rat.Controller);
        Assert.True(rat.HasSubtype(CardSubtype.Rat));
        Assert.Equal((1, 1), rat.PrintedPowerToughness);
        Assert.Equal(new[] { ManaColor.Black }, CardColors.GetColors(rat));
        Assert.False(BlockLegality.CanBlock(rat, challenger, out _));
        Assert.Equal(ZoneType.Exile, opposing.Zone);

        IEnumerable<Permanent> Tokens() => you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken);
    }
}
