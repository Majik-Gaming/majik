using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Whole cards that change a color, with the other lines printed on them (CR 105.3, 613.1e).</summary>
[OwnCardRows("a color change beside a second effect: several targets at once of which one is left out, and an exile that asks for the color")]
public sealed class ColorChangingCardsInAGameTests
{
    private static ActivatedAbility Ability(Permanent source, int index = 0) =>
        source.Abilities.OfType<ActivatedAbility>().ElementAt(index);

    private static void Choose(TestGame game, Player player, params string[] colors) =>
        game.Script(player).QueueChoice(options => [.. options.Where(option => colors.Contains(option.ToString()))]);

    private static async Task Use(TestGame game, Player player, ActivatedAbility ability, string mana, params object[] targets)
    {
        if (mana.Length > 0) game.AddMana(player, mana);
        Assert.True(await game.ActivateAsync(player, ability, targets));
    }

    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
    }

    // CR 602.5b: "only once each turn" follows the Aura, whatever it enchants; CR 611.2c: the color stays without it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DreamCoatIsUsedOnceEachTurnAndItsColorsStay(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Hill Giant");
        var coat = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Dream Coat", "U", first);
        await game.ResolveAsync();
        // White and black, in the printed order of the five colors.
        game.Script(game.Alice).QueueModes(0, 2);
        await Use(game, game.Alice, Ability(coat), "");
        await game.ResolveAsync();
        Assert.True(CurrentCharacteristics.Colors(first).SetEquals([ManaColor.White, ManaColor.Black]));

        using (game.Game.EnterScope()) coat.AttachTo(second);
        Assert.False(await game.ActivateAsync(game.Alice, Ability(coat)));
        await game.RunTurnAsync(game.Bob);
        game.SetTurn(game.Bob, turn: 3);
        game.Script(game.Alice).QueueModes(4);
        await Use(game, game.Alice, Ability(coat), "");
        await game.ResolveAsync();
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(second));
        ScenarioKit.Leave(game, coat);
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(second));
        Assert.True(CurrentCharacteristics.Colors(first).SetEquals([ManaColor.White, ManaColor.Black]));
    }

    // CR 113.8, 602.2: the granted ability is the creature's, so its controller uses it and chooses the color.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SisaysIngenuityServesTheCreaturesController(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var target = (Permanent)game.Place(game.Alice, "Hill Giant");
        var hand = game.Alice.Zones.Hand.Count;
        await ScenarioKit.Cast(game, game.Alice, "Sisay's Ingenuity", "U", host);
        await game.ResolveAsync();
        Assert.Equal(hand + 1, game.Alice.Zones.Hand.Count);
        Assert.Empty(target.EffectiveAbilities.OfType<ActivatedAbility>());
        var lent = Assert.Single(host.EffectiveAbilities.OfType<ActivatedAbility>());
        game.AddMana(game.Alice, "2U");
        Assert.False(await game.ActivateAsync(game.Alice, lent, target));
        Choose(game, game.Bob, "Blue");
        await Use(game, game.Bob, lent, "2U", target);
        await game.ResolveAsync();
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(target));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal([ManaColor.Red], CurrentCharacteristics.Colors(target));
    }

    // CR 603.3d: the only enchantment is its own controller's, and the trigger has to take it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CloudchaserKestrelTakesTheOnlyEnchantmentThereIs(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var titan = (Permanent)game.Place(game.Alice, "Opal Titan");
        game.Script(game.Alice).QueueTargets([titan]);
        var kestrel = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Cloudchaser Kestrel", "1WW");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, titan.Zone);
        var swamp = (Permanent)game.Place(game.Bob, "Swamp");
        await Use(game, game.Alice, Ability(kestrel), "W", swamp);
        await game.ResolveAsync();
        Assert.Equal([ManaColor.White], CurrentCharacteristics.Colors(swamp));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Empty(CurrentCharacteristics.Colors(swamp));
    }

    // CR 509.1h: a block that stands isn't undone by shadow. CR 702.34a: the flashed back card is exiled.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TraitorsClutchFromTheGraveyardAfterBlocks(int seats)
    {
        using var game = Seats(seats);
        var foe = game.Players[^1];
        var attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        var blocker = (Permanent)game.Place(foe, "Trained Armodon");
        attacker.ClearSummoningSickness();
        var clutch = game.Place(foe, "Traitor's Clutch", ZoneType.Graveyard);
        await Declare(game, game.Alice, (attacker, foe));
        game.SetTurn(game.Alice, StateMachine.StepStateType.DeclareBlockers);
        game.AddMana(foe, "1B");
        game.Script(foe).QueueTargets([blocker]);
        Assert.True(await game.ActAsync(foe, new PriorityAction.CastSpell(clutch, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse("{1}{B}")))),
            string.Join("; ", game.Script(foe).ActionsReversed));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, clutch.Zone);
        Assert.Equal([ManaColor.Black], CurrentCharacteristics.Colors(blocker));
        Assert.Equal((4, 3), (blocker.GetEffectivePower(), blocker.GetEffectiveToughness()));
        Assert.True(CombatAbilities.HasKeyword(blocker, "Shadow"));
        Assert.False(BlockLegality.CanBlock(blocker, attacker, game.Services.Effects));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KavuChameleonCannotBeCounteredInAnyColor(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var chameleon = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Kavu Chameleon", "3GG");
        var spell = game.Services.Stack.Top!;
        await ScenarioKit.Cast(game, game.Bob, "Chaoslace", "R", spell);
        await ResolveTop(game);
        game.Script(game.Bob).QueueMode(0);
        await ScenarioKit.Cast(game, game.Bob, "Blue Elemental Blast", "U", spell);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, chameleon.Zone);
        Assert.Equal([ManaColor.Red], CurrentCharacteristics.Colors(chameleon));

        Choose(game, game.Alice, "White");
        await Use(game, game.Alice, Ability(chameleon), "G");
        await game.ResolveAsync();
        Assert.Equal([ManaColor.White], CurrentCharacteristics.Colors(chameleon));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal([ManaColor.Red], CurrentCharacteristics.Colors(chameleon));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CalderaKavuGrowsAndChangesColor(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var kavu = (Permanent)game.Place(game.Alice, "Caldera Kavu");
        await Use(game, game.Alice, Ability(kavu), "1B");
        Choose(game, game.Alice, "Blue");
        await Use(game, game.Alice, Ability(kavu, 1), "G");
        await game.ResolveAsync();
        Assert.Equal((3, 3), (kavu.GetEffectivePower(), kavu.GetEffectiveToughness()));
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(kavu));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal((2, 2), (kavu.GetEffectivePower(), kavu.GetEffectiveToughness()));
        Assert.Equal([ManaColor.Red], CurrentCharacteristics.Colors(kavu));
    }

    // CR 608.2d, 613.7: the color is chosen on resolution, and the activation that resolves last decides it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WildMongrelTwiceOnTheStack(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var mongrel = (Permanent)game.Place(game.Alice, "Wild Mongrel");
        game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.Place(game.Alice, "Serra Angel", ZoneType.Hand);
        var hand = game.Alice.Zones.Hand.Count;
        await Use(game, game.Alice, Ability(mongrel), "");
        await Use(game, game.Alice, Ability(mongrel), "");
        Assert.Equal(hand - 2, game.Alice.Zones.Hand.Count);
        Choose(game, game.Alice, "Black");
        Choose(game, game.Alice, "White");
        await ResolveTop(game);
        Assert.Equal([ManaColor.Black], CurrentCharacteristics.Colors(mongrel));
        Assert.Equal(3, mongrel.GetEffectivePower());
        await game.ResolveAsync();
        Assert.Equal([ManaColor.White], CurrentCharacteristics.Colors(mongrel));
        Assert.Equal((4, 4), (mongrel.GetEffectivePower(), mongrel.GetEffectiveToughness()));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(mongrel));
    }

    // CR 400.7a: the color given to a permanent spell until end of turn ends on the permanent at cleanup.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BlindSeersColorOnASpellEndsOnThePermanent(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Bob);
        var seer = (Permanent)game.Place(game.Alice, "Blind Seer");
        var bears = await ScenarioKit.Cast(game, game.Bob, "Grizzly Bears", "1G");
        Choose(game, game.Alice, "Red");
        await Use(game, game.Alice, Ability(seer), "1U", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.Equal([ManaColor.Red], CurrentCharacteristics.Colors(bears));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(bears));
    }

    // CR 702.26d, 611.2c, 707.2: the object keeps its color; a copy of it takes the printed one.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThePermanentKeepsItsColorAndItsCopyDoesNot(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var bears = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Grizzly Bears", "1G");
        await ScenarioKit.Cast(game, game.Alice, "Thoughtlace", "U", game.Services.Stack.Top!);
        await game.ResolveAsync();
        var copy = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        Assert.Equal("Grizzly Bears", copy.GetEffectiveName());
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(copy));

        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Act of Treason", "2R", bears);
        await game.ResolveAsync();
        Assert.Same(game.Bob, bears.Controller);
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(bears));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(game.Alice, bears.Controller);

        await ScenarioKit.Cast(game, game.Alice, "Reality Ripple", "1U", bears);
        await game.ResolveAsync();
        Assert.False(bears.IsPresentOnBattlefield);
        await game.RunTurnAsync(game.Alice);
        Assert.True(bears.IsPresentOnBattlefield);
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(bears));
    }

    // CR 608.3b, 702.16c, 704.5m: an Aura of the wrong color never attaches, or falls off.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task ProtectionAsksTheAurasCurrentColor(int seats, bool onStack)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        host.AddAbility(new ProtectionAbility("blue"));
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Holy Strength", "W", host);
        if (!onStack) await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Bob, "Thoughtlace", "U", onStack ? game.Services.Stack.Top! : aura);
        await ResolveTop(game);
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(aura));
        await game.ResolveAsync();
        using (game.Game.EnterScope()) while (game.CheckStateBasedActions()) { }
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Equal([ManaColor.White], CurrentCharacteristics.Colors(aura));
        Assert.Equal(2, host.GetEffectivePower());
    }

    // CR 601.2c: "one or more" needs a target and takes several; a land is no creature.
    [Theory]
    [InlineData("Dwarven Song", "R", ManaColor.Red)]
    [InlineData("Heaven's Gate", "W", ManaColor.White)]
    [InlineData("Sea Kings' Blessing", "U", ManaColor.Blue)]
    [InlineData("Sylvan Paradise", "G", ManaColor.Green)]
    [InlineData("Touch of Darkness", "B", ManaColor.Black)]
    public async Task OneOrMoreCreaturesShareTheColor(string name, string mana, ManaColor color)
    {
        using var game = Seats(4);
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Bob, "Swamp");
        game.AddMana(game.Alice, mana);
        Assert.False(await game.CastAsync(game.Alice, card));
        var targets = game.Players.Select(player => game.Place(player, "Ornithopter")).ToArray();
        game.Script(game.Alice).QueueTargets([.. targets[..3]]);
        Assert.True(await game.CastAsync(game.Alice, card), CastRefusals(game));
        await game.ResolveAsync();
        foreach (var target in targets[..3]) Assert.Equal([color], CurrentCharacteristics.Colors(target));
        Assert.Empty(CurrentCharacteristics.Colors(targets[3]));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Empty(CurrentCharacteristics.Colors(targets[0]));
    }

    // CR 614.1a, 614.12: "a black or red permanent, spell, or card" reads the color the object has as it leaves.
    [Theory]
    [InlineData("Deathlace", "B", true)]
    [InlineData("Lifelace", "G", false)]
    public async Task ExileInsteadOfTheGraveyardAsksTheCurrentColor(string lace, string mana, bool exiled)
    {
        using var game = Seats(2);
        game.Services.Replacements.Register(new GraveyardExileReplacement((Permanent)game.Place(game.Alice, "Plains"),
            GraveyardExileClause.Parse("If a black or red permanent, spell, or card not on the battlefield would be put into a graveyard, exile it instead.")!));
        var creature = game.Place(game.Bob, "Hill Giant");
        if (exiled) creature = game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, lace, mana, creature);
        await game.ResolveAsync();
        ScenarioKit.Leave(game, creature);
        Assert.Equal(exiled ? ZoneType.Exile : ZoneType.Graveyard, creature.Zone);

        var opt = await ScenarioKit.Cast(game, game.Bob, exiled ? "Opt" : "Lightning Bolt", exiled ? "U" : "R",
            exiled ? [] : [game.Alice]);
        await ScenarioKit.Cast(game, game.Alice, lace, mana, game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Equal(exiled ? ZoneType.Exile : ZoneType.Graveyard, opt.Zone);
    }

    // CR 702.13b, 702.36b: fear and intimidate compare the colors the creatures have now, on both sides of the block.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FearAndIntimidateAskTheCurrentColor(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var boar = (Permanent)game.Place(game.Alice, "Bladetusk Boar");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        var angel = (Permanent)game.Place(game.Bob, "Serra Angel");
        await ScenarioKit.Cast(game, game.Alice, "Aphotic Wisps", "B", bears);
        await game.ResolveAsync();
        Assert.True(Blocks(giant, boar));
        Assert.False(Blocks(angel, boar));
        Assert.False(Blocks(giant, bears));
        Assert.False(Blocks(angel, bears));

        await Recolor("Deathlace", "B", giant);
        Assert.False(Blocks(giant, boar));
        Assert.True(Blocks(giant, bears));
        await Recolor("Purelace", "W", boar);
        Assert.False(Blocks(giant, boar));
        Assert.True(Blocks(angel, boar));

        bool Blocks(Permanent blocker, Permanent attacker) => BlockLegality.CanBlock(blocker, attacker, game.Services.Effects);

        async Task Recolor(string lace, string mana, Permanent target)
        {
            await ScenarioKit.Cast(game, game.Alice, lace, mana, target);
            await game.ResolveAsync();
        }
    }
}
