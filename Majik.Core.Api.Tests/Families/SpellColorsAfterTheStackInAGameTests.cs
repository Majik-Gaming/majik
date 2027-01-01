using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A color given to a spell belongs to that one object until it has left the stack (CR 105.3, 400.7, 707.10).</summary>
public sealed class SpellColorsAfterTheStackInAGameTests
{
    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
    }

    private static async Task Stacked(TestGame game) =>
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(
            game.Alice, game.Players.ToDictionary(p => p, p => (Players.Agents.IPlayerAgent)game.Script(p)), game.Context()));

    // CR 608.2h: "that spell's colors" are the ones it had as it last was on the stack, also once it was countered.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AWatcherRemembersTheChangedColorOfASpellThatLeft(int seats, bool countered)
    {
        using var game = Seats(seats);
        var titan = (Permanent)game.Place(game.Alice, "Opal Titan");
        game.SetTurn(game.Bob);
        var wolf = await ScenarioKit.Cast(game, game.Bob, "Watchwolf", "GW");
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        await Stacked(game);
        await ScenarioKit.Cast(game, game.Bob, "Thoughtlace", "U", spell);
        await ResolveTop(game);
        if (countered)
        {
            await ScenarioKit.Cast(game, game.Alice, "Counterspell", "UU", spell);
            await ResolveTop(game);
            Assert.Equal(ZoneType.Graveyard, wolf.Zone);
            Assert.True(CurrentCharacteristics.Colors(wolf).SetEquals([ManaColor.Green, ManaColor.White]));
        }
        await game.ResolveAsync();

        Assert.True(titan.IsEffectivelyCreature());
        Assert.True(Protection.HasProtectionFromColor(titan, ManaColor.Blue));
        Assert.False(Protection.HasProtectionFromColor(titan, ManaColor.Green));
        Assert.False(Protection.HasProtectionFromColor(titan, ManaColor.White));
    }

    // CR 707.2, 707.10: the original and its copy each have their own color, in both directions.
    [Theory]
    [InlineData(2, true, false)]
    [InlineData(4, true, false)]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(2, false, true)]
    [InlineData(4, false, true)]
    public async Task DamageHasTheColorOfTheObjectThatResolves(int seats, bool changeCopy, bool originalLeaves)
    {
        using var game = Seats(seats);
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bolt = await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", first);
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, game.Bob);
        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        var changed = changeCopy ? copy : original;
        await ScenarioKit.Cast(game, game.Bob, "Thoughtlace", "U", changed);
        await ResolveTop(game);
        Assert.Equal([changeCopy ? ManaColor.Blue : ManaColor.Red], CurrentCharacteristics.Colors(copy));
        Assert.Equal([changeCopy ? ManaColor.Red : ManaColor.Blue], CurrentCharacteristics.Colors(original));
        // The card stands for the original (CR 707.10), whatever happened to the copy.
        Assert.Equal([changeCopy ? ManaColor.Red : ManaColor.Blue], CurrentCharacteristics.Colors(bolt));

        first.AddAbility(new ProtectionAbility("blue"));
        if (originalLeaves) Majik.Core.Spells.SpellStackExit.Return(game.Services.Stack, original);
        await ResolveTop(game);
        using (game.Game.EnterScope()) while (game.CheckStateBasedActions()) { }
        Assert.Equal(changeCopy ? ZoneType.Battlefield : ZoneType.Graveyard, first.Zone);
        if (changeCopy) await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, first.Zone);
    }

    // CR 400.7: a countered or returned card is a new object. Cast again it has its printed color.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACardThatIsCastAgainHasItsPrintedColor(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var bears = await ScenarioKit.Cast(game, game.Alice, "Grizzly Bears", "1G");
        await ScenarioKit.Cast(game, game.Alice, "Deathlace", "B", game.Services.Stack.Top!);
        await ResolveTop(game);
        Assert.Equal([ManaColor.Black], CurrentCharacteristics.Colors(bears));
        Majik.Core.Spells.SpellStackExit.Return(game.Services.Stack, (Spell)game.Services.Stack.Top!);
        Assert.Equal(ZoneType.Hand, bears.Zone);
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(bears));

        game.AddMana(game.Alice, "1G");
        Assert.True(await game.CastAsync(game.Alice, bears));
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(bears));
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors((Spell)game.Services.Stack.Top!));
        await game.ResolveAsync();
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(bears));
    }

    // CR 400.7a, 603.6a: a creature spell that became red is a red creature as it enters, and one that stopped being red isn't.
    [Theory]
    [InlineData(2, "Chaoslace", "R", "Grizzly Bears", "1G", 2)]
    [InlineData(4, "Chaoslace", "R", "Grizzly Bears", "1G", 2)]
    [InlineData(2, "Moonlace", "U", "Hill Giant", "3R", 1)]
    [InlineData(4, "Moonlace", "U", "Hill Giant", "3R", 1)]
    public async Task AnEntryTriggerAsksTheChangedColor(int seats, string lace, string laceMana, string name, string mana, int power)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var denizen = (Permanent)game.Place(game.Alice, "Foundry Street Denizen");
        await ScenarioKit.Cast(game, game.Alice, name, mana);
        await ScenarioKit.Cast(game, game.Alice, lace, laceMana, game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Equal(power, denizen.GetEffectivePower());
    }

    // CR 614.12: a filter that looks at the spell as it is about to enter reads the same color as every other question.
    [Fact]
    public async Task EveryReaderOfTheCardSeesTheSpellsColor()
    {
        using var game = Seats(2);
        game.SetTurn(game.Alice);
        var bears = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Grizzly Bears", "1G");
        await ScenarioKit.Cast(game, game.Alice, "Thoughtlace", "U", game.Services.Stack.Top!);
        await ResolveTop(game);
        Assert.Equal(ZoneType.Stack, bears.Zone);
        foreach (var effects in new[] { null, game.Services.Effects })
        {
            bears.ActiveEffects = effects;
            Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(bears));
            Assert.Equal([ManaColor.Blue], LiveRead.Colors(bears));
            Assert.True(LiveRead.HasSettledColor(bears, ManaColor.Blue));
            Assert.False(LiveRead.HasSettledColor(bears, ManaColor.Green));
        }
    }

    // CR 613.1e, 613.7: waking as a creature changes no color, and a color change neither wakes nor ends the form.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task AnEnchantmentThatWakesKeepsTheColorItWasGiven(int seats, bool colorFirst)
    {
        using var game = Seats(seats);
        var titan = (Permanent)game.Place(game.Alice, "Opal Titan");
        if (colorFirst) await Recolor();
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        Assert.True(titan.IsEffectivelyCreature());
        if (!colorFirst) await Recolor();

        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(titan));
        Assert.Equal((4, 4), (titan.GetEffectivePower(), titan.GetEffectiveToughness()));
        Assert.True(Protection.HasProtectionFromColor(titan, ManaColor.Green));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(titan));

        async Task Recolor()
        {
            await ScenarioKit.Cast(game, game.Alice, "Thoughtlace", "U", titan);
            await game.ResolveAsync();
        }
    }
}
