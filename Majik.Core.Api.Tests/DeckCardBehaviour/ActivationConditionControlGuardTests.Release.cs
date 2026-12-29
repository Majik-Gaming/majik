using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class ActivationConditionControlGuardTests
{
    public static TheoryData<string, string> ReleaseLines => new()
    {
        { "Atarka Beastbreaker", "Formidable" },
        { "Atarka Pummeler", "Formidable" },
        { "Caged Zombie", "Morbid" },
        { "Dragon-Scarred Bear", "Formidable" },
        { "Groundling Pouncer", "Opposing flier" },
        { "Krosan Avenger", "Threshold" },
        { "Krosan Restorer", "Threshold" },
        { "Ragamuffyn", "Hellbent" },
        { "Sacred White Deer", "Yanggu" },
        { "Skitterskin", "Another colorless creature" },
        { "Vedalken Certarch", "Metalcraft" },
        { "Vengeful Devil", "Morbid" },
    };

    [Theory]
    [MemberData(nameof(ReleaseLines))]
    public async Task PrintedRestrictionIsCheckedWhenTheNewControllerActivates(string name, string condition)
    {
        using var game = new TestGame(carol: new());
        var you = game.Bob;
        game.SetTurn(you, turn: 2);
        var source = Steal(game, name);
        source.ClearSummoningSickness();
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef { Timing.If: not null });
        var restriction = Assert.IsAssignableFrom<ActivatedAbilityDef>(ability.Definition).Timing.If!;
        game.AddMana(you, "5UBGRR");

        var target = name is "Krosan Restorer" or "Vedalken Certarch"
            ? (Permanent)game.Place(game.Carol, "Forest") : null;
        if (target is not null)
            game.Script(you).OtherTargets = _ => [target];
        else if (name == "Vengeful Devil")
            game.Script(you).OtherTargets = _ => [game.Carol];
        if (name == "Krosan Restorer") target!.Tap();

        // Where applicable, give the previous controller enough to meet the restriction before the new controller does.
        ICard? held = null;
        switch (condition)
        {
            case "Formidable":
                game.Place(game.Alice, "Craw Wurm");
                game.Place(game.Alice, "Grizzly Bears");
                break;
            case "Opposing flier":
                game.Place(you, "Air Elemental");
                break;
            case "Threshold":
                for (var i = 0; i < 7; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
                for (var i = 0; i < 6; i++) game.Place(you, "Forest", ZoneType.Graveyard);
                break;
            case "Hellbent":
                held = game.Place(you, "Island", ZoneType.Hand);
                break;
            case "Yanggu":
                game.Place(game.Alice, Yanggu());
                break;
            case "Another colorless creature":
                game.Place(game.Alice, "Ornithopter");
                break;
            case "Metalcraft":
                for (var i = 0; i < 3; i++) game.Place(game.Alice, "Ornithopter");
                for (var i = 0; i < 2; i++) game.Place(you, "Ornithopter");
                break;
        }

        Assert.False(restriction.Holds(source, you));
        var mana = you.ManaPool.Total;
        Assert.False(await game.ActivateAsync(you, ability));
        Assert.Equal(mana, you.ManaPool.Total);
        Assert.False(source.IsTapped);

        if (condition == "Morbid")
        {
            await CheckMorbid(game, name, source, ability, restriction);
            return;
        }

        var supporter = condition switch
        {
            "Formidable" => game.Place(you, "Craw Wurm"),
            "Opposing flier" => game.Place(game.Carol, "Air Elemental"),
            "Threshold" => game.Place(you, "Forest", ZoneType.Graveyard),
            "Yanggu" => game.Place(you, Yanggu()),
            "Another colorless creature" or "Metalcraft" => game.Place(you, "Ornithopter"),
            "Hellbent" => null,
            _ => throw new ArgumentOutOfRangeException(nameof(condition)),
        };

        ICard? drawn = null;
        if (held is not null)
        {
            game.Services.Zones.MoveCard(held, ZoneType.Hand, ZoneType.Exile);
            var fodder = game.Place(you, "Forest");
            game.Script(you).QueueFromBattlefield(fodder);
            drawn = game.Place(you, "Mountain", ZoneType.Library);
        }

        var power = source.GetEffectivePower();
        var toughness = source.GetEffectiveToughness();
        Assert.True(restriction.Holds(source, you));
        Assert.True(await game.ActivateAsync(you, ability));

        // CR 602.1b, 602.5: the restriction is checked on activation. Remove its support before resolution.
        if (supporter is not null)
            game.Services.Zones.MoveCard(supporter, supporter.Zone, ZoneType.Exile);
        else
            game.Services.Zones.MoveCard(held!, ZoneType.Exile, ZoneType.Hand);
        Assert.False(restriction.Holds(source, you));
        await game.ResolveAsync();

        switch (name)
        {
            case "Atarka Beastbreaker":
                Assert.Equal((power + 4, toughness + 4), (source.GetEffectivePower(), source.GetEffectiveToughness()));
                break;
            case "Atarka Pummeler":
                Assert.True(CombatAbilities.HasMenace(source));
                break;
            case "Groundling Pouncer":
                Assert.Equal((power + 1, toughness + 3), (source.GetEffectivePower(), source.GetEffectiveToughness()));
                Assert.True(CombatAbilities.HasFlying(source));
                break;
            case "Krosan Restorer":
                Assert.False(target!.IsTapped);
                break;
            case "Vedalken Certarch":
                Assert.True(target!.IsTapped);
                break;
            case "Ragamuffyn":
                Assert.Equal(ZoneType.Hand, drawn!.Zone);
                break;
            case "Sacred White Deer":
                Assert.Equal(24, you.LifeTotal);
                break;
            default:
                Assert.Equal(1, source.RegenerationShieldCount);
                break;
        }
    }

    private static Planeswalker Yanggu()
    {
        var walker = new Planeswalker("Fixture planeswalker", "{2}{G}", 3);
        walker.AddSubtype(CardSubtype.Yanggu);
        return walker;
    }

    private static async Task CheckMorbid(TestGame game, string name, Permanent source,
        ActivatedAbility ability, ConditionDef restriction)
    {
        var you = game.Bob;
        game.Leave(game.Place(game.Carol, "Grizzly Bears"), ZoneType.Graveyard);
        Assert.True(restriction.Holds(source, you));
        Assert.True(await game.ActivateAsync(you, ability));
        await game.ResolveAsync();
        Assert.Equal(name == "Caged Zombie" ? (18, 18) : (20, 19), (game.Alice.LifeTotal, game.Carol.LifeTotal));

        // CR 117.4, 500.2: morbid is monotone during this turn and the stack empties before the next one.
        game.Place(you, "Forest", ZoneType.Library);
        await game.RunTurnAsync(you, turn: 3);
        game.AddMana(you, "1B");
        Assert.False(source.IsTapped);
        Assert.False(restriction.Holds(source, you));
        Assert.False(await game.ActivateAsync(you, ability));
    }
}
