using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Malevolent Whispers takes and strengthens a creature until cleanup, and has madness (CR 514.2, 702.35).</summary>
[Trait("Color", "R")]
public sealed class MalevolentWhispersTests
{
    private const string Name = "Malevolent Whispers";

    [Fact]
    public void BuildsThePrintedSpell()
    {
        using var game = new TestGame();
        var card = Assert.IsAssignableFrom<Card>(game.Place(game.Alice, Name, ZoneType.Hand));

        Assert.Equal(Name, card.Name);
        Assert.Equal("{3}{R}", card.ManaCost);
        Assert.True(card.HasType(CardType.Sorcery));
        Assert.Contains(ManaColor.Red, CardColors.GetColors(card));
        Assert.Equal(ManaCost.Parse("{3}{R}"), card.PrintedMadnessCost);
        Assert.Same(game.Alice, card.Owner);
        Assert.Same(game.Alice, card.Controller);
    }

    [Fact]
    public async Task StealsUntapsAndStrengthensTheCreatureThroughCleanup()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, Name, ZoneType.Hand);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        bear.Tap();
        game.AddMana(game.Alice, "3R");

        Assert.True(await game.CastAsync(game.Alice, card, bear));
        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(1, request.MinTargets);
        Assert.Equal(1, request.MaxTargets);
        await game.ResolveAsync();

        Assert.Same(game.Alice, bear.Controller);
        Assert.False(bear.IsTapped);
        Assert.True(bear.HasEffectiveKeyword("Haste"));
        Assert.Equal(4, bear.GetEffectivePower());
        Assert.Equal(2, bear.GetEffectiveToughness());

        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(game.Bob, bear.Controller);
        Assert.False(bear.HasEffectiveKeyword("Haste"));
        Assert.Equal(2, bear.GetEffectivePower());
    }
}
