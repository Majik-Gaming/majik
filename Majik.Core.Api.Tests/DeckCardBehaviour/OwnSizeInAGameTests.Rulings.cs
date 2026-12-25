using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

// The rulings of a counted size: damage beside a count that grows, control, last known information, a copy of the
// creature spell, a copy that ends, the switch of layer 7d, and a copied game.
public sealed partial class OwnSizeInAGameTests
{
    [Theory]
    [InlineData(false, ZoneType.Battlefield, 3, 4)] // the Bolt is the third type: 3 damage on a 3/4
    [InlineData(true, ZoneType.Graveyard, 3, 4)] // an instant was there already: 3 damage on a 2/3; then a creature card too
    public async Task ABoltIsInTheGraveyardBeforeTarmogoyfIsChecked(bool instantAlready, ZoneType ends, int power, int toughness)
    {
        using var game = Table(2);
        game.Place(game.Bob, "Mountain", ZoneType.Graveyard);
        game.Place(game.Bob, instantAlready ? "Giant Growth" : "Grizzly Bears", ZoneType.Graveyard);
        var goyf = (Creature)game.Place(game.Alice, "Tarmogoyf");
        Assert.Equal((2, 3), Size(goyf));
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");

        Assert.True(await game.CastAsync(game.Bob, bolt, goyf));
        await game.ResolveAsync();

        // CR 608.2n, 704.3: the spell is in the graveyard when state-based actions are checked.
        Assert.Equal(ends, goyf.Zone);
        Assert.Equal((power, toughness), goyf.CardPowerAndToughness());
        if (ends == ZoneType.Battlefield) Assert.Equal((power, toughness), Size(goyf));
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public void AStolenCreatureCountsForItsControllerAndForItsOwnerOnceItLeft(int seats)
    {
        using var game = Table(seats);
        foreach (var _ in Enumerable.Range(0, 3)) game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.Place(game.Bob, "Forest");
        game.Place(game.Bob, "Island");
        var masumaro = (Creature)game.Place(game.Alice, "Masumaro, First to Live");
        var maro = (Creature)game.Place(game.Alice, "Territorial Maro");
        Assert.Equal((6, 6), Size(masumaro));
        Assert.Equal((0, 0), Size(maro));

        game.Services.Effects.Register(ControlEffects.Gain(masumaro, game.Bob));
        game.Services.Effects.Register(ControlEffects.Gain(maro, game.Bob));

        // CR 109.5: "you" is the controller of the permanent.
        Assert.Equal((2, 2), Size(masumaro));
        Assert.Equal((4, 4), Size(maro));

        game.Leave(masumaro, ZoneType.Hand);
        // CR 108.4a: its owner's again, and one of the cards it counts there.
        Assert.Equal((8, 8), masumaro.CardPowerAndToughness());
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ItsPowerAsItLastExistedCountsItself(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Sol Ring");
        var juggernaut = (Creature)game.Place(game.Alice, "Darksteel Juggernaut");
        var swords = game.Place(game.Bob, "Swords to Plowshares", ZoneType.Hand);
        game.AddMana(game.Bob, "W");
        var life = game.Alice.LifeTotal;

        Assert.True(await game.CastAsync(game.Bob, swords, juggernaut));
        await game.ResolveAsync();

        // CR 608.2h: two artifacts, itself among them, though one is left now.
        Assert.Equal(ZoneType.Exile, juggernaut.Zone);
        Assert.Equal(life + 2, game.Alice.LifeTotal);
        Assert.Equal((1, 1), juggernaut.CardPowerAndToughness());
    }

    [Theory]
    [InlineData("Territorial Maro", 2, 2, 4, 4)]
    [InlineData("People of the Woods", 1, 1, 1, 2)]
    [InlineData("An-Havva Constable", 2, 2, 2, 2)]
    [InlineData("Aysen Crusader", 2, 2, 2, 2)]
    [InlineData("Tarmogoyf", 1, 2, 1, 2)]
    [InlineData("Darksteel Juggernaut", 0, 0, 0, 0)]
    public async Task ACopyOfTheSpellShowsItsOwnSize(string name, int power, int toughness, int morePower, int moreToughness)
    {
        using var game = Table(2);
        foreach (var land in new[] { "Forest", "Swamp", "Island" }) game.Place(game.Alice, land);
        game.Place(game.Bob, "Forest");
        game.Place(game.Bob, "Grizzly Bears");
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, "Mountain", ZoneType.Graveyard);
        game.Game.ObserveCard = (seen, zone) => CardObservation.Capture(game.Game, seen, zone);
        game.AddMana(game.Alice, "WWWWWGGGGG");
        Assert.True(await game.CastAsync(game.Alice, card));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Bob);
        var copy = Assert.IsType<StackSpell>(game.Services.Stack.Top);

        // CR 604.3, 707.10: the copy has the ability and "you" is its controller.
        var shown = StateSnapshotter.SnapshotStackObjectCore(copy, game.Bob).Card!;
        Assert.Equal((power, toughness), (shown.Power, shown.Toughness));
        game.Place(game.Bob, "Bayou");
        shown = StateSnapshotter.SnapshotStackObjectCore(copy, game.Alice).Card!;
        Assert.Equal((morePower, moreToughness), (shown.Power, shown.Toughness));
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public void ATokenCopyCountsForItself(int seats)
    {
        using var game = Table(seats);
        var goyf = (Creature)game.Place(game.Alice, "Tarmogoyf");
        var masumaro = (Creature)game.Place(game.Alice, "Masumaro, First to Live");
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        var tokens = new List<Creature>();
        using (game.Game.EnterScope())
            foreach (var original in new[] { goyf, masumaro })
                tokens.AddRange(TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones).Cast<Creature>());

        Assert.Equal([(0, 1), (2, 2)], tokens.Select(Size));
        game.Place(game.Alice, "Sol Ring", ZoneType.Graveyard);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        Assert.Equal([(1, 2), (4, 4)], tokens.Select(Size));
        Assert.Equal((1, 2), Size(goyf));
    }

    [Fact]
    public void ACopyThatEndsLeavesTheSizeBehind()
    {
        using var game = Table(2);
        game.Place(game.Alice, "Sol Ring");
        var juggernaut = (Creature)game.Place(game.Alice, "Darksteel Juggernaut");
        var bears = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var goyf = (Creature)game.Place(game.Bob, "Tarmogoyf");

        var onBears = CopyEffects.RegisterCopy(game.Services.Effects, bears, juggernaut);
        var onGoyf = CopyEffects.RegisterCopy(game.Services.Effects, goyf, juggernaut);
        Assert.Equal((2, 2), Size(bears));
        Assert.Equal((2, 2), Size(goyf));

        game.Services.Effects.Unregister(onBears);
        Assert.Equal((1, 1), Size(goyf));
        Assert.Equal((2, 2), Size(bears));
        game.Services.Effects.Unregister(onGoyf);
        Assert.Equal((0, 1), Size(goyf));
    }

    [Theory]
    [InlineData("Tarmogoyf", 2, 3)]
    [InlineData("Lhurgoyf", 1, 2)]
    [InlineData("Soulless One", 1, 1)]
    [InlineData("Masumaro, First to Live", 2, 2)]
    [InlineData("Darksteel Juggernaut", 2, 2)]
    [InlineData("Territorial Maro", 4, 4)]
    [InlineData("An-Havva Constable", 2, 2)]
    [InlineData("Aven Trailblazer", 2, 2)]
    [InlineData("Aysen Crusader", 2, 2)]
    [InlineData("People of the Woods", 1, 1)]
    [InlineData("Treefolk Seedlings", 2, 1)]
    [InlineData("Wintermoor Commander", 2, 1)]
    [InlineData("Wight of the Reliquary", 3, 3)]
    public void ACopiedGameCountsItsOwnCards(string name, int power, int toughness)
    {
        using var game = Table(4);
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Sol Ring");
        game.Place(game.Alice, "Mountain", ZoneType.Graveyard);
        game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var card = (Creature)game.Place(game.Alice, name);
        Assert.Equal((power, toughness), Size(card));

        var fork = SandboxGame.From(game.Players, new GameRandom(7), _ => new ScriptedAgent(),
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var copied = Assert.IsType<Creature>(fork.State.CardMap[card.InstanceId]);
        Assert.Equal((power, toughness), Size(copied));

        // What happens to the copy stays there, and the count follows it.
        var alice = fork.State.PlayerFor(game.Alice);
        using (fork.Game.EnterScope())
            foreach (var each in alice.Zones.Graveyard.GetCards().Concat(alice.Zones.Hand.GetCards())
                         .Concat(alice.Zones.Battlefield.GetCards().Where(c => c.Name != name)).ToList())
                fork.Game.Services.Zones.MoveCard(each, each.Zone, ZoneType.Exile);
        Assert.Equal((power, toughness), Size(card));
        var alone = new TestGame();
        using (alone) Assert.Equal(Size((Creature)alone.Place(alone.Alice, name)), Size(copied));
    }

    [Fact]
    public void AnAddedBasicLandTypeAndALostOneChangeDomain()
    {
        using var game = Table(2);
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Stomping Ground");
        var maro = (Creature)game.Place(game.Alice, "Territorial Maro");
        var birds = (Creature)game.Place(game.Alice, "Aven Trailblazer");
        var woods = (Creature)game.Place(game.Alice, "People of the Woods");
        Assert.Equal([(4, 4), (2, 2), (1, 2)], new[] { maro, birds, woods }.Select(Size));

        // CR 305.6, 613.1d: every land is a Swamp too, Urborg itself among them.
        var urborg = game.Enter(game.Bob, "Urborg, Tomb of Yawgmoth");
        Assert.Equal([(6, 6), (2, 3), (1, 2)], new[] { maro, birds, woods }.Select(Size));

        // CR 305.7: the nonbasic land is a Mountain and no Forest.
        game.Leave((Permanent)urborg, ZoneType.Exile);
        game.Enter(game.Bob, "Blood Moon");
        Assert.Equal([(4, 4), (2, 2), (1, 1)], new[] { maro, birds, woods }.Select(Size));
    }
}
