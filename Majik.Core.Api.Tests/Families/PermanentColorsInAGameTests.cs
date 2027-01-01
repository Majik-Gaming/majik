using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class PermanentColorsInAGameTests
{
    // CR 601.2c, 608.2b, 608.2d: an empty optional target slot still draws, but every announced target becoming illegal
    // counters the spell. With one legal target, the controller chooses one color and changes that object.
    [Theory]
    [InlineData(2, 0, true)]
    [InlineData(4, 0, true)]
    [InlineData(2, 1, false)]
    [InlineData(4, 1, false)]
    [InlineData(2, 2, true)]
    [InlineData(4, 2, true)]
    public async Task SwayOfIllusionDrawsOnlyWhenItCanResolve(int seats, int announcements, bool draws)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Elite Vanguard");
        var card = game.Place(game.Alice, "Sway of Illusion", ZoneType.Hand);
        var before = game.Alice.Zones.Hand.Count;
        game.Script(game.Alice).QueueTargets(new object[] { first, second }[..announcements]);
        await CannotBeCounteredGames.Cast(game, game.Alice, card, "1U");
        Assert.Equal(before - 1, game.Alice.Zones.Hand.Count);
        if (announcements > 0) first.AddAbility(new ProtectionAbility("blue"));
        InstructionGame.QueueColor(game, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(before - 1 + (draws ? 1 : 0), game.Alice.Zones.Hand.Count);
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(first));
        Assert.Equal([announcements == 2 ? ManaColor.Red : ManaColor.White], CurrentCharacteristics.Colors(second));
    }

    // CR 509.1b, 509.1h, 702.16e: changing the attacker's color after blocks can prevent its damage.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLeprechaunsTriggerChangesCombatDamageAfterTheBlockStands(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var leprechaun = (Permanent)game.Place(game.Alice, "Aisling Leprechaun");
        leprechaun.AddAbility(new ProtectionAbility("green"));
        var lion = (Permanent)game.Place(game.Bob, "Silvercoat Lion");
        Assert.Equal([ManaColor.White], CurrentCharacteristics.Colors(lion));
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(lion, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(leprechaun, lion)]));
        var life = game.Alice.LifeTotal;

        await game.RunTurnAsync(game.Bob);

        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(lion));
        Assert.Equal(ZoneType.Battlefield, leprechaun.Zone);
        Assert.Equal(life, game.Alice.LifeTotal);
    }

    // CR 105.3, 613.1e, 613.7: an additive color leaves printed colors, two replacements are ordered,
    // and the later one only applies through cleanup.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AdditionReplacementAndCleanupUseTheSameColorLayer(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var faerie = (Permanent)game.Place(game.Alice, "Indigo Faerie");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "U");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(faerie.Abilities.OfType<ActivatedAbility>()), target));
        await game.ResolveAsync();
        Assert.True(CurrentCharacteristics.Colors(target).SetEquals([ManaColor.Blue, ManaColor.Green]));

        await ScenarioKit.Cast(game, game.Alice, "Purelace", "W", target);
        await game.ResolveAsync();
        Assert.Equal([ManaColor.White], CurrentCharacteristics.Colors(target));

        await ScenarioKit.Cast(game, game.Alice, "Touch of Darkness", "B", target);
        await game.ResolveAsync();
        Assert.Equal([ManaColor.Black], CurrentCharacteristics.Colors(target));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal([ManaColor.White], CurrentCharacteristics.Colors(target));
    }
}
