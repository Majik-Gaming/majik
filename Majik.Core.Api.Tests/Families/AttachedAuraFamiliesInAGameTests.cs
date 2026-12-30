using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>An Aura that makes what it enchants a creature, for as long as it is attached (CR 205.1b, 303.4, 613.1d,
/// 613.4b).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(AttachedAnimationFamily.FamilyName)]
public sealed class AttachedAnimationInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static TheoryData<string> Cards() => FamilyRegistry.Reader<AttachedAnimationFamily>().Cards();

    /// <summary>An Aura whose "Enchant artifact" line is played by <see cref="CastOnAnArtifact"/>.</summary>
    internal static bool Enchants(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        && PrintedLines.Of(card).Any(line => new EnchantCreatureFamily().Read(card, line) is { Parameters: "artifact" })
        && PrintedLines.Of(card).Any(line => new AttachedAnimationFamily().Read(card, line) is not null);

    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
    {
        new AttachedAnimationInAGameTests().TheEnchantedArtifactIsACreatureOfThatSizeUntilTheAuraLeaves(name);
        return Task.CompletedTask;
    });

    // CR 303.4a, 702.5a, 608.3: cast from hand, it can target an artifact of either player and nothing else, and enters
    // attached.
    internal static async Task CastOnAnArtifact(string card, int seats)
    {
        using var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        NodePilot.Table.Count();
        game.SetTurn(game.Alice);
        // An Aura that draws on entry needs a card to draw (CR 704.5b).
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var mine = (Permanent)game.Place(game.Alice, "Prophetic Prism");
        var theirs = (Permanent)game.Place(game.Bob, "Mind Stone");
        game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, card, ZoneType.Hand);
        game.AddMana(game.Alice, "WWUUBBRRGG");

        var offered = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, theirs));
        await game.ResolveAsync();

        Assert.Equal(2, offered.Count);
        Assert.Contains(mine, offered);
        Assert.Contains(theirs, offered);
        Assert.Same(theirs, aura.AttachedTo);
    }

    // CR 613.6, 613.8. Neither effect reads a characteristic to find its host. The later size wins,
    // and the first one applies again when the later Aura leaves, without a pass over the battlefield.
    [Fact]
    public void AnAttachmentNeedsNoOrderedTypePassToKeepItsHostInBothLayers()
    {
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Mind Stone");
        var other = (Permanent)game.Place(game.Bob, "Mind Stone");
        AttachedAuraGames.AttachedTo(game, "Ensoul Artifact", host);
        var later = AttachedAuraGames.AttachedTo(game, "Mightstone's Animation", host);
        Assert.Equal((4, 4), (host.GetEffectivePower(), host.GetEffectiveToughness()));
        Assert.False(CurrentCharacteristics.HasType(other, CardType.Creature));

        game.Leave(later, ZoneType.Graveyard);
        Assert.Equal((5, 5), (host.GetEffectivePower(), host.GetEffectiveToughness()));
        Assert.Equal(0, game.Services.Effects.TypePasses);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void TheEnchantedArtifactIsACreatureOfThatSizeUntilTheAuraLeaves(string card)
    {
        var reading = FamilyRegistry.Reader<AttachedAnimationFamily>().LinesOf(card)[0].Parameters.Split(';');
        var size = (int.Parse(reading[2]), int.Parse(reading[3]));
        using var game = new TestGame();
        NodePilot.Table.Count();
        var prism = (Permanent)game.Place(game.Alice, "Prophetic Prism");
        var aura = AttachedAuraGames.AttachedTo(game, card, prism);

        Assert.True(CurrentCharacteristics.HasType(prism, CardType.Artifact));
        Assert.True(CurrentCharacteristics.HasType(prism, CardType.Creature));
        Assert.Equal(size, (prism.GetEffectivePower(), prism.GetEffectiveToughness()));
        if (reading[1].Length != 0) Assert.Contains(reading[1], prism.GetEffectiveSubtypes().Select(s => s.ToString()));

        game.Leave(aura, ZoneType.Graveyard);
        game.CheckStateBasedActions();

        Assert.False(CurrentCharacteristics.HasType(prism, CardType.Creature));
        Assert.Equal(ZoneType.Battlefield, prism.Zone);
    }
}

/// <summary>An Aura's return of the card the permanent it enchanted became (CR 303.4, 400.7e, 603.10a).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(AttachedDepartureReturnFamily.FamilyName)]
public sealed class AttachedDepartureReturnInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static TheoryData<string> Cards() => FamilyRegistry.Reader<AttachedDepartureReturnFamily>().Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new AttachedDepartureReturnInAGameTests().TheCardOfTheEnchantedPermanentReturnsToItsOwnersHand(name));

    private static string Host(string card) =>
        FamilyRegistry.Reader<AttachedDepartureReturnFamily>().LinesOf(card)[0].Parameters switch
        {
            "creature dies" => "Grizzly Bears",
            "land dies" => "Forest",
            _ => "Prophetic Prism",
        };

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task TheCardOfTheEnchantedPermanentReturnsToItsOwnersHand(string card)
    {
        using var game = new TestGame();
        NodePilot.Table.Count();
        var host = (Permanent)game.Place(game.Bob, Host(card));
        var aura = AttachedAuraGames.AttachedTo(game, card, host);

        game.Leave(host, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, host.Zone);
        Assert.Contains(host, game.Bob.Zones.Hand.GetCards());
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    [Fact]
    public async Task ACardThatLeftTheGraveyardFirst_IsNotReturned()
    {
        using var game = new TestGame();
        var prism = (Permanent)game.Place(game.Alice, "Prophetic Prism");
        AttachedAuraGames.AttachedTo(game, "Tezzeret's Touch", prism);

        game.Leave(prism, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        game.Services.Zones.MoveCard(prism, ZoneType.Graveyard, ZoneType.Exile, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, prism.Zone);
    }

    [Fact]
    public async Task AHostThatIsExiled_ReturnsNothing()
    {
        using var game = new TestGame();
        var prism = (Permanent)game.Place(game.Alice, "Prophetic Prism");
        AttachedAuraGames.AttachedTo(game, "Tezzeret's Touch", prism);

        game.Leave(prism, ZoneType.Exile);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, prism.Zone);
    }
}

file static class AttachedAuraGames
{
    /// <summary><paramref name="card"/> on the battlefield, attached to <paramref name="host"/>. Not cast: an Aura with an
    /// unproved line is refused as a spell (#4895), and these lines work from the battlefield.</summary>
    internal static Permanent AttachedTo(TestGame game, string card, Permanent host)
    {
        game.SetTurn(game.Alice);
        var aura = (Permanent)game.Place(game.Alice, card);
        aura.AttachTo(host);
        game.CheckStateBasedActions();
        Assert.Same(host, aura.AttachedTo);
        Assert.Equal(ZoneType.Battlefield, aura.Zone);
        return aura;
    }
}
