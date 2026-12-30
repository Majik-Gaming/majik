using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ChosenSourceAndManaSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("spell-instruction", "shield/chosen source", "zone identity", ReadTime.Event),
            "Deflecting Palm", "family:spell-instruction(chosen-source-shield;the next time a source of your choice would deal "
            + "damage to you this turn%2C prevent that damage. If damage is prevented this way%2C Deflecting Palm deals that much "
            + "damage to that source's controller)", "spell.Effect",
            new EffectDef.PreventNextFromChosenSource(PreventedThen.ReturnDamage, PrintedReference: "Deflecting Palm"),
            typeof(ChosenSourceAfterBlinkInAGameTests), nameof(ChosenSourceAfterBlinkInAGameTests.TheShieldKeepsTheOldObject),
            [2], ["Hill Giant", "Flicker of Fate"]),
        new(new("spell-instruction", "mana output", "spending restriction", ReadTime.Pay),
            "False Dawn", "family:spell-instruction(replace-your-colored-mana;until end of turn%2C spells and abilities you "
            + "control that would add colored mana instead add that much white mana. Until end of turn%2C you may spend white "
            + "mana as though it were mana of any color)", "spell.Effect", new EffectDef.ReplaceYourColoredMana(ManaColor.White, true),
            typeof(RestrictedTapManaInAGameTests), nameof(RestrictedTapManaInAGameTests.ReplacingTheColorLeavesTheRestrictionOnTheMana),
            [2], ["Haven of the Spirit Dragon", "Thraben Inspector", "Universal Automaton"]),
    ];
}

public sealed class ChosenSourceAfterBlinkInAGameTests
{
    [Theory, SecondEffectCase]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheShieldKeepsTheOldObject(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var foe = game.Bob;
        var creature = game.Place(foe, "Hill Giant");
        var original = creature.Ref;
        game.Script(you).QueueFromPile(creature);
        await ScenarioKit.Cast(game, you, "Deflecting Palm", "RW");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, foe, "Flicker of Fate", "1W", creature);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.NotEqual(original, creature.Ref);
        using var scope = game.Game.EnterScope();

        Assert.Equal(3, DamageFunnel.Deal(you, 3, creature));
        Assert.Equal((17, 20), (you.LifeTotal, foe.LifeTotal));
        Assert.Single(game.Services.Replacements.Registered<DamageIntent>());
    }
}
