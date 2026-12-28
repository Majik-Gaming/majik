using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DevotionGodsInAGameTests
{
    private const string Priest = "Containment Priest";
    private const string Grumgully = "Grumgully, the Generous";

    // CR 614.12 and Heliod's ruling: its own symbol is absent for replacements and present for triggers.
    [Theory]
    [InlineData(2, Priest, 4)]
    [InlineData(4, Priest, 4)]
    [InlineData(2, Priest, 5)]
    [InlineData(4, Priest, 5)]
    [InlineData(2, Grumgully, 4)]
    [InlineData(4, Grumgully, 4)]
    [InlineData(2, Grumgully, 5)]
    [InlineData(4, Grumgully, 5)]
    public async Task EnteringGodOnlyCountsItsOwnSymbolAfterEntry(int seats, string replacement, int devotion)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var scott = (Permanent)game.Place(you, "Chief Montgomery Scott");
        game.Place(replacement == Priest ? game.Bob : you, replacement);
        game.Place(you, "Soul Warden");
        var vanguard = game.Place(you, "Elite Vanguard");
        for (var i = 2; i < devotion; i++) game.Place(you, "Elite Vanguard");
        var heliod = (Permanent)game.Place(you, Heliod, ZoneType.Hand);
        var life = you.LifeTotal;

        var put = Assert.Single(scott.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.MayPutFromHand });
        scott.ClearSummoningSickness();
        game.Script(you).QueueFromHand(heliod);
        game.AddMana(you, "6");
        Assert.True(await game.ActivateAsync(you, put));
        // Soul Warden's gain can put Heliod's counter elsewhere, so it cannot mask an entry counter.
        game.Script(you).QueueTargets([vanguard]);
        await game.ResolveAsync();

        var exiled = devotion == 5 && replacement == Priest;
        Assert.Equal(exiled ? ZoneType.Exile : ZoneType.Battlefield, heliod.Zone);
        Assert.Equal(devotion == 5 && replacement == Grumgully ? 1 : 0, heliod.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(life + (exiled ? 0 : 1), you.LifeTotal);
        // In exile it is a creature card regardless of devotion.
        Assert.True(heliod.IsEffectivelyCreature());
    }

    [Theory]
    [InlineData(2, 0, Heliod)]
    [InlineData(2, 1, Heliod)]
    [InlineData(4, 0, Heliod)]
    [InlineData(4, 1, Heliod)]
    [InlineData(2, 0, Klothys)]
    [InlineData(2, 1, Klothys)]
    [InlineData(4, 0, Klothys)]
    [InlineData(4, 1, Klothys)]
    public async Task ADevotionGodUsesTheSameThresholdForEitherReplacementOrder(int seats, int order, string name)
    {
        var colors = name == Heliod ? new[] { ManaColor.White } : new[] { ManaColor.Red, ManaColor.Green };
        var threshold = name == Heliod ? 5 : 7;
        foreach (var devotion in new[] { threshold - 1, threshold })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            game.SetTurn(you);
            var scott = (Permanent)game.Place(you, "Chief Montgomery Scott");
            game.Place(game.Bob, Priest);
            game.Place(you, Grumgully);
            game.Place(you, "Soul Warden");
            var cost = ManaCost.OfType(colors[0], devotion - Devotion.To(you, colors));
            game.Place(you, (Card)DefinitionBuild.Build(CardDefinition.Enchantment("Entry Devotion", cost.ToBraceString()).Build(), you));
            var god = (Permanent)game.Place(you, name, ZoneType.Hand);
            var life = you.LifeTotal;
            var put = Assert.Single(scott.Abilities.OfType<ActivatedAbility>(),
                ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.MayPutFromHand });
            scott.ClearSummoningSickness();
            game.Script(you).QueueFromHand(god);
            if (name == Heliod) game.Script(you).QueueTargets([scott]);
            game.Script(you).QueueReplacementOrder(order);
            game.AddMana(you, "6");
            Assert.True(await game.ActivateAsync(you, put));
            await game.ResolveAsync();

            Assert.Equal(devotion < threshold ? ZoneType.Battlefield : ZoneType.Exile, god.Zone);
            Assert.Equal(0, god.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(life + (devotion < threshold ? 1 : 0), you.LifeTotal);
        }
    }
}
