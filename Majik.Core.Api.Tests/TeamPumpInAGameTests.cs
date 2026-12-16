using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class TeamPumpInAGameTests
{
    [Theory]
    [InlineData("Glorious Charge", "1W", 1, 1, false)]
    [InlineData("On the Job", "2WW", 2, 1, true)]
    public async Task CastUsesCurrentControlAndStillRunsTheOtherParagraph(
        string name, string mana, int power, int toughness, bool investigates)
    {
        using var game = new TestGame(carol: new TestSeat());
        var home = Bear(game, game.Alice);
        var borrowed = Bear(game, game.Bob);
        var lent = Bear(game, game.Alice);
        var bystander = Bear(game, game.Carol);
        game.Services.Effects.Register(ControlEffects.Gain(borrowed, game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(lent, game.Bob));
        Assert.Same(game.Bob, borrowed.Owner);
        Assert.Same(game.Alice, lent.Owner);
        Assert.Same(game.Alice, borrowed.Controller);
        Assert.Same(game.Bob, lent.Controller);

        var spell = await Cast(game, name, mana);
        Assert.Empty(spell.ChosenTargets);
        AssertStats(2, 2, home, borrowed, lent, bystander);
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.GetCards(), c => c.HasSubtype(CardSubtype.Clue));

        // Observe the Clue as it enters to check the printed order of the composed effect.
        (int Power, int Toughness)? atClueEntry = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card.HasSubtype(CardSubtype.Clue) && e.Card.Zone == ZoneType.Battlefield)
                atClueEntry = (home.GetEffectivePower(), home.GetEffectiveToughness());
        });
        await game.ResolveAsync();

        AssertStats(2 + power, 2 + toughness, borrowed, home);
        AssertStats(2, 2, lent, bystander);
        Assert.Equal(investigates ? (2 + power, 2 + toughness) : ((int, int)?)null, atClueEntry);
        Assert.Equal(investigates ? 1 : 0, game.Alice.Zones.Battlefield.GetCards().Count(c => c.HasSubtype(CardSubtype.Clue)));
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        AssertStats(2, 2, home, borrowed, lent, bystander);
    }

    [Fact]
    public async Task MembershipLocksAtResolutionAndTracksTheSameBattlefieldObject()
    {
        using var game = new TestGame(carol: new TestSeat());
        var borrowed = Bear(game, game.Carol);
        var lent = Bear(game, game.Alice);
        var blinked = Bear(game, game.Alice);
        var land = (Permanent)game.Place(game.Alice, "Plains");
        var laterLand = (Permanent)game.Place(game.Alice, "Plains");
        await Cast(game, "Glorious Charge", "1W");

        game.Services.Effects.Register(ControlEffects.Gain(borrowed, game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(lent, game.Bob));
        TypeEffects.RegisterLandAnimation(game.Services.Effects, land, null, 2, 3, grantsHaste: false);
        var entrantInResponse = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        AssertStats(3, 3, borrowed, blinked, entrantInResponse);
        AssertStats(3, 4, land);
        AssertStats(2, 2, lent);

        game.Services.Effects.Register(ControlEffects.Gain(borrowed, game.Bob));
        game.Services.Effects.Register(ControlEffects.Gain(lent, game.Alice));
        TypeEffects.RegisterLandAnimation(game.Services.Effects, laterLand, null, 2, 3, grantsHaste: false);
        var lateEntrant = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        var oldObject = blinked.Ref;
        var resolution = new ResolutionContext(game.Alice, null, game.Context(game.Alice), []);
        await game.Services.Zones.MoveCardAsync(blinked, ZoneType.Battlefield, ZoneType.Exile, resolution);
        await game.Services.Zones.MoveCardAsync(blinked, ZoneType.Exile, ZoneType.Battlefield, resolution, game.Alice);
        Assert.NotEqual(oldObject, blinked.Ref);

        AssertStats(3, 3, borrowed, entrantInResponse);
        AssertStats(3, 4, land);
        AssertStats(2, 2, lent, lateEntrant, blinked);
        AssertStats(2, 3, laterLand);
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        AssertStats(2, 2, borrowed, entrantInResponse);
        AssertStats(2, 3, land, laterLand);
    }

    [Fact]
    public async Task LandThatStopsBeingACreatureKeepsTheBonusForWhenItIsOneAgain()
    {
        using var game = new TestGame(carol: new TestSeat());
        var land = (Permanent)game.Place(game.Alice, "Plains");
        var effects = game.Services.Effects;
        var before = effects.RegisteredEffects.ToHashSet();
        TypeEffects.RegisterLandAnimation(effects, land, null, 2, 3, grantsHaste: false);
        var animation = effects.RegisteredEffects.Where(e => !before.Contains(e)).ToList();
        await Cast(game, "Glorious Charge", "1W");
        await game.ResolveAsync();
        AssertStats(3, 4, land);

        foreach (var effect in animation) effects.Unregister(effect);
        Assert.False(land.IsEffectivelyCreature());

        // CR 611.2c: the set was fixed at resolution, so the same object still has the bonus.
        TypeEffects.RegisterLandAnimation(effects, land, null, 2, 3, grantsHaste: false);
        AssertStats(3, 4, land);
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        AssertStats(2, 3, land);
    }

    [Fact]
    public async Task ReverberateCopyPumpsOnlyTheCopyControllersTeam()
    {
        using var game = new TestGame(carol: new TestSeat());
        var alices = Bear(game, game.Bob);
        var bobs = Bear(game, game.Alice);
        var carols = Bear(game, game.Carol);
        game.Services.Effects.Register(ControlEffects.Gain(alices, game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(bobs, game.Bob));
        var original = await Cast(game, "Glorious Charge", "1W");
        var reverberate = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        Assert.True(await game.CastAsync(game.Bob, reverberate, original));

        var afterCopy = new List<(int Alice, int Bob, int Carol)>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is Spell { IsCopy: true } copy && ReferenceEquals(copy.Card, original.Card))
                afterCopy.Add((alices.GetEffectivePower(), bobs.GetEffectivePower(), carols.GetEffectivePower()));
        });
        await game.ResolveAsync();

        Assert.Equal((2, 3, 2), Assert.Single(afterCopy));
        AssertStats(3, 3, alices, bobs);
        AssertStats(2, 2, carols);
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        AssertStats(2, 2, alices, bobs, carols);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(64)]
    public async Task RegistersExactlyOneEffectPerMatchAndRemovesThemAtCleanup(int matches)
    {
        using var game = new TestGame(carol: new TestSeat());
        for (var i = 0; i < matches; i++)
        {
            var owner = game.Players[i % game.Players.Count];
            var creature = Bear(game, owner);
            if (owner != game.Alice) game.Services.Effects.Register(ControlEffects.Gain(creature, game.Alice));
        }
        var bob = Bear(game, game.Bob);
        var carol = Bear(game, game.Carol);
        var effectCount = game.Services.Effects.EffectCount;
        await Cast(game, "Glorious Charge", "1W");
        await game.ResolveAsync();

        Assert.Equal(effectCount + matches, game.Services.Effects.EffectCount);
        AssertStats(2, 2, bob, carol);
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        Assert.Equal(effectCount, game.Services.Effects.EffectCount);
    }

    private static Permanent Bear(TestGame game, Player owner) =>
        (Permanent)game.Place(owner, "Grizzly Bears");

    private static void AssertStats(int power, int toughness, params Permanent[] creatures) =>
        Assert.All(creatures, c => Assert.Equal((power, toughness), (c.GetEffectivePower(), c.GetEffectiveToughness())));

    private static async Task<Spell> Cast(TestGame game, string name, string mana)
    {
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, card));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.NotNull(spell.Program);
        if (name == "On the Job")
            Assert.Equal(ScryfallCardFactory.SpellDefinitionSource.Template, spell.Program.Origin.Route);
        else
        {
            Assert.NotNull(card.Definition);
            Assert.Same(card.Definition.Faces[0], spell.Program.Origin.Face);
        }
        return spell;
    }
}
