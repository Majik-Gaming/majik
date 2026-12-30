using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Api.Tests.WholeCards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>What may be named as "a source of your choice", and what a shield against it still knows of an object that
/// has left (CR 609.7a, 609.7b, 615.9).</summary>
[OwnCardRows("which objects may be named as a source and what the shield knows of one that has left, with hidden zones and pairs of cards")]
public sealed class ChosenSourceShieldRulesInAGameTests
{
    /// <summary>CR 400.2, 609.7a. A card that says how it enters has a replacement wherever it is; it is no source, and
    /// the cards in hands and libraries are nobody's to see.</summary>
    [Theory]
    [InlineData("Boros Guildgate")]
    [InlineData("Boros Garrison")]
    [InlineData("Fiery Temper")]
    public async Task NoCardInAHandLibraryOrGraveyardIsOffered(string name)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var hidden = new List<Card>();
        foreach (var seat in game.Players)
            foreach (var zone in new[] { ZoneType.Hand, ZoneType.Library, ZoneType.Graveyard })
                hidden.Add(game.Place(seat, name, zone));
        var giant = game.Place(game.Bob, "Hill Giant");
        var palm = game.Place(you, "Deflecting Palm", ZoneType.Hand);
        game.AddMana(you, "RW");
        IReadOnlyList<ICard> offered = [];
        game.Script(you).QueueFromPile(cards => { offered = cards; return giant; });

        Assert.True(await game.CastAsync(you, palm));
        await game.ResolveAsync();

        Assert.Contains(giant, offered);
        Assert.Empty(offered.Intersect(hidden));
    }

    /// <summary>CR 400.2, 609.7a, 611.2. The spell whose effect still lasts can be named from the graveyard, and not once
    /// its card is back in a hand or library.</summary>
    [Theory]
    [InlineData(ZoneType.Graveyard, true)]
    [InlineData(ZoneType.Hand, false)]
    [InlineData(ZoneType.Library, false)]
    public async Task ASpellWhoseEffectLastsIsOfferedOnlyWhereItsCardIsPublic(ZoneType zone, bool named)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var spell = game.Place(game.Bob, "Skullcrack", zone);
        game.Services.Replacements.Register(new CantGainLife(untilEndOfTurn: true, source: spell));
        var palm = game.Place(game.Alice, "Deflecting Palm", ZoneType.Hand);
        game.AddMana(game.Alice, "RW");
        IReadOnlyList<ICard> offered = [];
        game.Script(game.Alice).QueueFromPile(cards => { offered = cards; return palm; });

        Assert.True(await game.CastAsync(game.Alice, palm));
        await game.ResolveAsync();

        Assert.Contains(palm, offered);
        Assert.Equal(named, offered.Contains(spell));
    }

    /// <summary>CR 120.1, 615.5, 609.7b. Palm deals the damage, and it was a red and white spell: a Circle that named it
    /// stops that damage although Palm is in the graveyard by then.</summary>
    [Theory]
    [InlineData("Circle of Protection: Red", 20)]
    [InlineData("Circle of Protection: White", 20)]
    [InlineData("Haazda Shield Mate", 20)]
    public async Task AShieldAgainstPalmStopsTheDamagePalmReturns(string shield, int life)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (you, foe) = (game.Alice, game.Bob);
        var bolt = game.Place(foe, "Lightning Bolt", ZoneType.Hand);
        var palm = game.Place(you, "Deflecting Palm", ZoneType.Hand);
        var circle = game.Place(foe, shield);
        game.AddMana(foe, "RW");
        game.AddMana(you, "RW");
        game.Script(you).QueueFromPile(bolt);
        game.Script(foe).QueueFromPile(cards => { Assert.Contains(palm, cards); return palm; });

        Assert.True(await game.CastAsync(foe, bolt, you));
        Assert.True(await game.CastAsync(you, palm));
        Assert.True(await game.ActivateAsync(foe, circle.Abilities.OfType<IActivatedAbility>().Single()));
        await game.ResolveAsync();

        Assert.Equal((20, life), (you.LifeTotal, foe.LifeTotal));
    }

    /// <summary>CR 615.12. Damage that can't be prevented is dealt, gives no life and leaves the shield waiting.</summary>
    [Fact]
    public async Task UnpreventableDamageLeavesTheShield()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (you, foe) = (game.Alice, game.Bob);
        var skullcrack = game.Place(foe, "Skullcrack", ZoneType.Hand);
        var reverse = game.Place(you, "Reverse Damage", ZoneType.Hand);
        game.AddMana(foe, "1R");
        game.AddMana(you, "1WW");
        game.Script(you).QueueFromPile(skullcrack);
        Assert.True(await game.CastAsync(foe, skullcrack, you));
        Assert.True(await game.CastAsync(you, reverse));
        await game.ResolveAsync();

        Assert.Equal(17, you.LifeTotal);
        Assert.Single(game.Services.Replacements.Registered<DamageIntent>().OfType<PreventNextDamageFromChosenSourceShield>());
    }

    /// <summary>CR 113.7a, 607.2d, 707.2. The color is the one chosen for this Circle, a copy's own choice included, and
    /// still known when the Circle left before its ability resolved.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACircleThatLeftStillKnowsItsColor(bool copy)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (you, foe) = (game.Alice, game.Bob);
        var first = copy ? foe : you;
        var circle = (Permanent)game.Place(first, "Story Circle", ZoneType.Hand);
        game.Script(first).QueueChoice(_ => [copy ? ManaColor.Blue : ManaColor.Red]);
        game.AddMana(first, "1WW");
        game.SetTurn(first);
        Assert.True(await game.CastAsync(first, circle));
        await game.ResolveAsync();
        if (copy)
        {
            game.SetTurn(you);
            var original = circle;
            circle = (Permanent)game.Place(you, "Copy Enchantment", ZoneType.Hand);
            game.AddMana(you, "2U");
            game.Script(you).QueueFromBattlefield(original);
            game.Script(you).QueueChoice(_ => [ManaColor.Red]);
            Assert.True(await game.CastAsync(you, circle));
            await game.ResolveAsync();
        }
        var fanatic = game.Place(foe, "Mogg Fanatic");
        var looter = game.Place(foe, "Merfolk Looter");
        game.AddMana(you, "W");
        IReadOnlyList<ICard> offered = [];
        game.Script(you).QueueFromPile(cards => { offered = cards; return fanatic; });
        Assert.True(await game.ActivateAsync(you, circle.EffectiveAbilities.OfType<IActivatedAbility>().Single()));
        game.Leave(circle, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Contains(fanatic, offered);
        Assert.DoesNotContain(looter, offered);
        // The Fanatic is gone as its ability deals the damage: its last known color counts.
        Assert.True(await game.ActivateAsync(foe, fanatic.Abilities.OfType<IActivatedAbility>().Single(), you));
        await game.ResolveAsync();
        Assert.Equal(20, you.LifeTotal);
    }

    /// <summary>CR 608.2h, 615.5. "That source's controller" is the last one, not the owner.</summary>
    [Fact]
    public async Task PalmHitsTheLastControllerOfASourceThatLeft()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var fanatic = (Permanent)game.Place(game.Bob, "Mogg Fanatic");
        fanatic.ChangeController(game.Carol);
        var palm = game.Place(you, "Deflecting Palm", ZoneType.Hand);
        game.AddMana(you, "RW");
        Assert.True(await game.ActivateAsync(game.Carol, fanatic.Abilities.OfType<IActivatedAbility>().Single(), you));
        game.Script(you).QueueFromPile(cards => { Assert.Contains(fanatic, cards); return fanatic; });
        Assert.True(await game.CastAsync(you, palm));
        await game.ResolveAsync();

        Assert.Equal((20, 20, 19), (you.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
    }

    /// <summary>CR 609.4b, 107.4c, 107.4e, 107.4f. White mana made under False Dawn pays a hybrid, a Phyrexian and a
    /// colored price; a land for two colors, a spell and "any color" all give white, and colorless mana stays.</summary>
    [Fact]
    public async Task FalseDawnRecolorsEverySourceOfYoursAndNoOther()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (you, foe) = (game.Alice, game.Bob);
        game.Place(you, "Plains", ZoneType.Library);
        game.Place(you, "Plains", ZoneType.Library);
        var garrison = game.Place(you, "Rakdos Carnarium");
        var birds = (Permanent)game.Place(you, "Birds of Paradise");
        birds.ClearSummoningSickness();
        var ritual = game.Place(you, "Dark Ritual", ZoneType.Hand);
        var dawn = game.Place(you, "False Dawn", ZoneType.Hand);
        var theirs = game.Place(foe, "Rakdos Carnarium");
        game.AddMana(you, "1W");
        Assert.True(await game.CastAsync(you, dawn));
        await game.ResolveAsync();

        await Tap(you, garrison);
        Assert.Equal((2, 0, 0), (you.ManaPool.White, you.ManaPool.Black, you.ManaPool.Red));
        await Tap(you, birds);
        Assert.Equal(3, you.ManaPool.White);
        Assert.True(await game.CastAsync(you, ritual)); // White pays for {B}.
        await game.ResolveAsync();
        Assert.Equal((5, 0), (you.ManaPool.White, you.ManaPool.Black));
        await Tap(foe, theirs);
        Assert.Equal((0, 1, 1), (foe.ManaPool.White, foe.ManaPool.Black, foe.ManaPool.Red));

        async Task Tap(Majik.Core.Players.Player player, Card land) =>
            Assert.True(await game.ActAsync(player, new Majik.Core.Players.Agents.PriorityAction.ActivateManaAbility(
                land, land.Abilities.OfType<IManaAbility>().First())));
    }

    /// <summary>The lines beside the shield, played on the shipped cards (CR 702.27a, 702.29a, 118.12a).</summary>
    [Fact]
    public async Task TheLinesBesideTheShieldWork()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        for (var i = 0; i < 4; i++) game.Place(you, "Plains", ZoneType.Library);
        var rune = game.Place(you, "Rune of Protection: Lands", ZoneType.Hand);
        game.AddMana(you, "2");
        var hand = you.Zones.Hand.Count;
        Assert.True(await game.ActivateAsync(you, rune.Abilities.OfType<IActivatedAbility>()
            .Single(ability => ActivationZone.WorksFrom(ability, ZoneType.Hand))));
        await game.ResolveAsync();
        Assert.Equal((ZoneType.Graveyard, hand), (rune.Zone, you.Zones.Hand.Count));

        var mate = game.Place(you, "Haazda Shield Mate");
        game.SetTurn(you, StepStateType.Upkeep);
        await game.BeginStepAsync(StepStateType.Upkeep);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, mate.Zone);
    }
}
