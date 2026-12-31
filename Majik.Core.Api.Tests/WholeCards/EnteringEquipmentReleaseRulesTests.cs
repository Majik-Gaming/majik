using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class EnteringEquipmentReleaseRulesTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Hookblade", "CW", "CC", "Flying", 1, 0, 2)]
    [InlineData("Hookblade", "CW", "CC", "Flying", 1, 0, 4)]
    [InlineData("Javelin of Lightning", "CR", "CCCC", "First strike", 0, 2, 2)]
    [InlineData("Javelin of Lightning", "CR", "CCCC", "First strike", 0, 2, 4)]
    public async Task TheEquipmentControllersTurnGovernsTheBearersBonus(
        string name, string castMana, string equipMana, string keyword, int permanentPower, int turnPower, int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var other = game.Bob;
        var wearer = (Permanent)game.Place(you, "Grizzly Bears");
        var replacement = (Permanent)game.Place(you, "Hill Giant");
        var equipment = (Permanent)game.Place(you, name, ZoneType.Hand);
        var flashes = turnPower != 0;
        game.SetTurn(flashes ? other : you);
        game.AddMana(you, castMana);
        Assert.True(await game.CastAsync(you, equipment));
        game.Script(you).QueueTargets([wearer]);
        await game.ResolveAsync();
        Assert.Same(wearer, equipment.AttachedTo);
        CheckBonus(active: !flashes);

        // Rule 109.5: transferring the bearer leaves "your turn" with the Equipment's controller.
        game.SetTurn(you, turn: 2);
        wearer.ChangeController(other);
        CheckBonus(active: true);
        equipment.ChangeController(other);
        CheckBonus(active: false);
        game.SetTurn(other, turn: 3);
        CheckBonus(active: true);

        equipment.ChangeController(you);
        game.SetTurn(you, turn: 4);
        game.AddMana(you, equipMana);
        Assert.True(await game.ActivateAsync(you, Assert.Single(equipment.EffectiveAbilities.OfType<EquipActivatedAbility>()),
            replacement));
        await game.ResolveAsync();
        Assert.Same(replacement, equipment.AttachedTo);
        Assert.Equal(2, wearer.GetEffectivePower());
        Assert.False(wearer.HasEffectiveKeyword(keyword));
        Assert.Equal(3 + permanentPower + turnPower, replacement.GetEffectivePower());
        Assert.True(replacement.HasEffectiveKeyword(keyword));

        void CheckBonus(bool active)
        {
            Assert.Equal(2 + permanentPower + (active ? turnPower : 0), wearer.GetEffectivePower());
            Assert.Equal(active, wearer.HasEffectiveKeyword(keyword));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RavagersMaceCountsDistinctPartyMembersOfItsController(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var other = game.Bob;
        var wearer = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(you, new Creature("Cleric or Rogue", "{B}", 1, 1, subtypes: [CardSubtype.Cleric, CardSubtype.Rogue]));
        var enemyWizard = game.Place(other, new Creature("Wizard", "{U}", 1, 1, subtypes: [CardSubtype.Wizard]));
        var equipment = (Permanent)game.Place(you, "Ravager's Mace", ZoneType.Hand);
        game.AddMana(you, "CBR");
        Assert.True(await game.CastAsync(you, equipment));
        game.Script(you).QueueTargets([wearer]);
        await game.ResolveAsync();
        Assert.Same(wearer, equipment.AttachedTo);
        Assert.True(wearer.HasEffectiveKeyword("Menace"));
        Assert.Equal(3, wearer.GetEffectivePower()); // Rule 700.8: one creature can fill only one role.

        var rogue = game.Place(you, new Creature("Rogue", "{B}", 1, 1, subtypes: [CardSubtype.Rogue]));
        game.Place(you, new Creature("Another Rogue", "{B}", 1, 1, subtypes: [CardSubtype.Rogue]));
        Assert.Equal(4, wearer.GetEffectivePower()); // At most one creature fills each role.
        game.Place(you, new Creature("Warrior", "{R}", 1, 1, subtypes: [CardSubtype.Warrior]));
        Assert.Equal(5, wearer.GetEffectivePower());
        wearer.ChangeController(other);
        Assert.Equal(5, wearer.GetEffectivePower());
        equipment.ChangeController(other);
        Assert.Equal(3, wearer.GetEffectivePower());
        equipment.ChangeController(you);
        game.Leave(enemyWizard, ZoneType.Exile);
        game.AddMana(you, "CCBR");
        Assert.True(await game.ActivateAsync(you, Assert.Single(equipment.EffectiveAbilities.OfType<EquipActivatedAbility>()),
            rogue));
        await game.ResolveAsync();
        Assert.Same(rogue, equipment.AttachedTo);
        Assert.Equal(2, wearer.GetEffectivePower());
        Assert.Equal(4, rogue.GetEffectivePower());
        Assert.True(rogue.HasEffectiveKeyword("Menace"));
    }
}
