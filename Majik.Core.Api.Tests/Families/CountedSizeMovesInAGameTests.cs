using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 604.3, 611.3a, 613.4: a counted size follows every way the counted things change without a card entering or
/// leaving: a transform, phasing, an attachment that moves, a counter, a name or a controller. Each size is read twice,
/// from the live game and from the board the layers compute, and the two must agree.</summary>
public sealed class CountedSizeMovesInAGameTests
{
    private const string Delver = "Delver of Secrets // Insectile Aberration";

    private static TestGame FourSeats() => new(carol: new(), dave: new(), playersGame: true);

    private static Permanent Put(TestGame game, Player player, string name, ZoneType zone = ZoneType.Battlefield) =>
        (Permanent)game.Place(player, name, zone);

    private static string Size(TestGame game, Permanent permanent)
    {
        var row = LegacyBoard.Capture(game.Game).Compute()[permanent.Ref];
        var (live, board) = ($"{permanent.GetEffectivePower()}/{permanent.GetEffectiveToughness()}", $"{row.Power}/{row.Toughness}");
        return live == board ? live : $"live {live}, board {board}";
    }

    private static void Transform(TestGame game, Permanent permanent)
    {
        using (game.Game.EnterScope())
            Assert.True(Transforming.Transform(ResolutionContext.For(permanent.Controller!, null, game.Context(), null), permanent));
    }

    private static void AddCounter(TestGame game, Permanent permanent, CounterType counter, int count = 1)
    {
        using (game.Game.EnterScope()) permanent.Counters.Add(counter, count);
    }

    private static void RemoveCounter(TestGame game, Permanent permanent, CounterType counter)
    {
        using (game.Game.EnterScope()) permanent.Counters.Remove(counter);
    }

    // CR 701.27h, 702.26b, 707.8a: a copy of one face on a card with one face is no double-faced permanent.
    [Fact]
    public async Task TransformedPermanentsAreCountedByTheFaceThatIsUp()
    {
        using var game = FourSeats();
        var connoisseur = Put(game, game.Alice, "Mutagen Connoisseur");
        var delver = Put(game, game.Alice, Delver);
        Assert.Equal("0/5", Size(game, connoisseur));
        Transform(game, delver);
        Assert.Equal("1/5", Size(game, connoisseur));
        Transform(game, delver);
        Assert.Equal("0/5", Size(game, connoisseur));
        Transform(game, delver);
        PhaseGroups.Apply([delver], []);
        Assert.Equal("0/5", Size(game, connoisseur));
        PhaseGroups.Apply([], [delver]);
        Assert.Equal("1/5", Size(game, connoisseur));

        TokenFactory.CreateCopies(delver, game.Alice, 1, game.Services.Zones);
        Assert.Equal("2/5", Size(game, connoisseur));
        game.Script(game.Alice).QueueFromPile(delver);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        Assert.Equal("Insectile Aberration", CardNames.Current(clone).Display);
        Assert.Equal(0, clone.GetEffectiveManaValue()); // CR 202.3b
        Assert.Equal("2/5", Size(game, connoisseur));

        delver.ChangeController(game.Bob);
        Assert.Equal("1/5", Size(game, connoisseur));
        delver.ChangeController(game.Alice);
        game.Leave(delver, ZoneType.Graveyard);
        Assert.Equal("1/5", Size(game, connoisseur));
    }

    // CR 701.27h, 712.6e: a modal card played with its back face up is transformed though it never turned over.
    [Fact]
    public async Task AModalCardPlayedByItsBackFaceIsTransformed()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var connoisseur = Put(game, game.Alice, "Mutagen Connoisseur");
        var card = game.Place(game.Alice, "Kazandu Mammoth", ZoneType.Hand);
        game.SetTurn(game.Alice);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []) { MdfcBackFace = true }));
        Assert.Equal("1/5", Size(game, connoisseur));
        Put(game, game.Alice, "Kazandu Mammoth");
        Assert.Equal("1/5", Size(game, connoisseur));
    }

    // CR 701.27h, 707.2: what a back face copies does not turn it over.
    [Fact]
    public void ABackFaceThatIsACopyOfAnotherCreatureStaysTransformed()
    {
        using var game = FourSeats();
        var connoisseur = Put(game, game.Alice, "Mutagen Connoisseur");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var delver = Put(game, game.Alice, Delver);
        Transform(game, delver);
        CopyEffects.RegisterCopy(game.Services.Effects, delver, bears);
        Assert.Equal("Grizzly Bears", CardNames.Current(delver).Display);
        Assert.Equal("1/5", Size(game, connoisseur));
    }

    // CR 700.9: any counter, any Equipment, or an Aura of the creature's own controller.
    [Fact]
    public void ModifiedCreaturesFollowAttachmentsCountersAndControllers()
    {
        using var game = FourSeats();
        var renegade = Put(game, game.Alice, "Upriser Renegade");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var giant = Put(game, game.Alice, "Hill Giant");
        var equipment = Put(game, game.Bob, "Bonesplitter");
        Assert.Equal("1/3", Size(game, renegade));
        equipment.AttachTo(bears);
        Assert.Equal("3/3", Size(game, renegade));
        equipment.AttachTo(renegade); // +2/+0 from the Equipment; it is no other creature
        Assert.Equal("3/3", Size(game, renegade));
        equipment.AttachTo(giant);
        Assert.Equal("3/3", Size(game, renegade));
        foreach (var phasing in new[] { equipment, giant })
        {
            PhaseGroups.Apply([phasing], []);
            Assert.Equal("1/3", Size(game, renegade));
            PhaseGroups.Apply([], [phasing]);
            Assert.Equal("3/3", Size(game, renegade));
        }

        var aura = Put(game, game.Alice, "Flight");
        aura.AttachTo(bears);
        Assert.Equal("5/3", Size(game, renegade));
        bears.ChangeController(game.Carol);
        Assert.Equal("3/3", Size(game, renegade));
        bears.ChangeController(game.Alice);
        Assert.Equal("5/3", Size(game, renegade));
        aura.ChangeController(game.Bob);
        Assert.Equal("3/3", Size(game, renegade));

        var vanguard = Put(game, game.Alice, "Elite Vanguard");
        AddCounter(game, vanguard, CounterType.Charge);
        Assert.Equal("5/3", Size(game, renegade));
        RemoveCounter(game, vanguard, CounterType.Charge);
        Assert.Equal("3/3", Size(game, renegade));
    }

    // "Each other": a counter on the Sentinels itself makes it larger once, not twice.
    [Fact]
    public void ACounterRaisesTheOtherSentinelsAndNotItsOwnCount()
    {
        using var game = FourSeats();
        var first = Put(game, game.Alice, "High Sentinels of Arashin");
        AddCounter(game, first, CounterType.PlusOnePlusOne, 2);
        Assert.Equal("5/6", Size(game, first));
        var second = Put(game, game.Alice, "High Sentinels of Arashin");
        Assert.Equal("5/6", Size(game, first));
        Assert.Equal("4/5", Size(game, second));
        AddCounter(game, second, CounterType.PlusOnePlusOne);
        Assert.Equal("6/7", Size(game, first));
        Assert.Equal("5/6", Size(game, second));
        PhaseGroups.Apply([first], []);
        Assert.Equal("4/5", Size(game, second));
    }

    // CR 201.2, 702.26b, 707.2, 613.1f: the name each has now, wherever it is; without its ability its own size is 0/0.
    [Fact]
    public void RatsAreCountedByTheNameTheyHaveNow()
    {
        using var game = FourSeats();
        var rats = Put(game, game.Bob, "Plague Rats");
        var others = Put(game, game.Carol, "Plague Rats");
        Assert.Equal("2/2", Size(game, rats));
        PhaseGroups.Apply([others], []);
        Assert.Equal("1/1", Size(game, rats));
        PhaseGroups.Apply([], [others]);
        Assert.Equal("2/2", Size(game, rats));
        CopyEffects.RegisterCopy(game.Services.Effects, others, Put(game, game.Alice, "Hill Giant"));
        Assert.Equal("1/1", Size(game, rats));
        game.Services.Effects.Register(AbilityEffects.LoseAll(rats));
        Assert.Equal("0/0", Size(game, rats));
    }

    // CR 613.1–613.4: two that count each other, a lost keyword, a base size set, a switch and a color.
    [Fact]
    public void EachLayerIsReadWhereItApplies()
    {
        using var game = FourSeats();
        var ooze = Put(game, game.Alice, "Ancient Ooze");
        var twin = Put(game, game.Alice, "Ancient Ooze");
        Assert.Equal("7/7", Size(game, ooze));
        Assert.Equal("7/7", Size(game, twin));

        var radiant = Put(game, game.Bob, "Radiant, Archangel");
        var skycat = Put(game, game.Bob, "Skycat Sovereign");
        Assert.Equal("4/4", Size(game, radiant));
        Assert.Equal("2/2", Size(game, skycat));
        game.Services.Effects.Register(AbilityEffects.LoseAll(skycat));
        Assert.Equal("3/3", Size(game, radiant));
        Assert.Equal("1/1", Size(game, skycat));

        var squawkroaster = Put(game, game.Carol, "Squawkroaster");
        Put(game, game.Carol, "Grizzly Bears");
        Assert.Equal("2/4", Size(game, squawkroaster));
        game.Services.Effects.Register(PtEffects.BecomesPt(squawkroaster, 1, 1));
        Assert.Equal("1/1", Size(game, squawkroaster));
        var ally = Put(game, game.Carol, "Earthen Ally");
        Assert.Equal("1/2", Size(game, ally));
        game.Services.Effects.Register(ColorEffects.BecomesColors(ally, [ManaColor.White, ManaColor.Blue], false));
        Assert.Equal("2/2", Size(game, ally));

        // Power and toughness are one number counted once; a later base toughness or a switch changes only the result.
        game.Services.Effects.Register(PtEffects.SwitchPt(ooze));
        Assert.Equal("7/7", Size(game, ooze));
        AddCounter(game, ooze, CounterType.MinusZeroMinusOne);
        Assert.Equal("6/7", Size(game, ooze));
        Assert.Equal("7/7", Size(game, twin));
    }

    // CR 109.5, 709.4, 712.6a, 716.4, 800.4a: a card in a graveyard is its owner's and has its front or its whole characteristics.
    [Fact]
    public void GraveyardsCountEachCardOnceByWhatItIsThere()
    {
        using var game = FourSeats();
        var scavenger = Put(game, game.Alice, "Nighthawk Scavenger");
        var wight = Put(game, game.Alice, "Wight of Precinct Six");
        var xande = Put(game, game.Bob, "Xande, Dark Mage");
        var bot = Put(game, game.Bob, "Runaway Trash-Bot");
        void Sizes(string scavengers, string wights, string xandes, string bots) => Assert.Equal(
            (scavengers, wights, xandes, bots), (Size(game, scavenger), Size(game, wight), Size(game, xande), Size(game, bot)));

        Sizes("1/3", "1/1", "3/3", "0/4");
        game.Place(game.Bob, "Kazandu Mammoth", ZoneType.Graveyard); // the land on its back is not counted
        Sizes("2/3", "2/2", "3/3", "0/4");
        game.Place(game.Bob, "Bonecrusher Giant", ZoneType.Graveyard); // its adventure is not counted
        Sizes("2/3", "3/3", "3/3", "0/4");
        game.Place(game.Bob, "Dryad Arbor", ZoneType.Graveyard);
        Sizes("3/3", "4/4", "3/3", "0/4");
        game.Place(game.Bob, "Wear // Tear", ZoneType.Graveyard);
        Sizes("4/3", "4/4", "4/4", "0/4");
        game.Place(game.Bob, "Spirited Companion", ZoneType.Graveyard);
        Sizes("5/3", "5/5", "4/4", "1/4");

        // A token never counts there (CR 111.7); a stolen creature goes to its owner's graveyard (CR 400.3).
        var token = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(1, 1), game.Bob, game.Services.Zones);
        game.Services.Zones.MoveCard(token, ZoneType.Battlefield, ZoneType.Graveyard);
        Sizes("5/3", "5/5", "4/4", "1/4");
        var stolen = Put(game, game.Bob, "Hill Giant");
        stolen.ChangeController(game.Alice);
        game.Leave(stolen, ZoneType.Graveyard);
        Sizes("5/3", "6/6", "4/4", "1/4");
        var lent = Put(game, game.Alice, "Hill Giant");
        lent.ChangeController(game.Bob);
        game.Leave(lent, ZoneType.Graveyard);
        Sizes("5/3", "6/6", "4/4", "1/4");

        game.Game.Leave(game.Bob, LeaveReason.Conceded);
        Assert.Equal(("1/3", "1/1"), (Size(game, scavenger), Size(game, wight)));
    }

    // CR 107.1b: a life total below zero takes nothing away. Without its ability the Shadow is as printed.
    [Fact]
    public void DeathsShadowFollowsItsControllersLife()
    {
        using var game = FourSeats();
        game.Alice.SetLifeTotal(12);
        var shadow = Put(game, game.Alice, "Death's Shadow");
        Assert.Equal("1/1", Size(game, shadow));
        game.Alice.SetLifeTotal(-5);
        Assert.Equal("13/13", Size(game, shadow));
        game.Alice.SetLifeTotal(5);
        game.Alice.GainLife(3);
        Assert.Equal("5/5", Size(game, shadow));
        game.Alice.LoseLife(2);
        Assert.Equal("7/7", Size(game, shadow));
        game.Services.Effects.Register(AbilityEffects.LoseAll(shadow));
        Assert.Equal("13/13", Size(game, shadow));
    }

    // CR 510.4: life gained with first-strike damage shrinks the Shadow before it deals its own.
    [Fact]
    public async Task LifeGainedByFirstStrikeCountsForRegularDamage()
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Swamp", 9)]);
        using var game = new TestGame(Seat(), Seat(), playersGame: true);
        game.Alice.SetLifeTotal(10);
        var shadow = (Creature)Put(game, game.Alice, "Death's Shadow");
        var knight = (Creature)Put(game, game.Alice, "White Knight");
        game.Services.Effects.Register(AbilityEffects.Grant(knight, "Lifelink"));
        shadow.ClearSummoningSickness();
        knight.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(shadow, game.Bob), new AttackerDeclaration(knight, game.Bob)]));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(12, game.Alice.LifeTotal);
        Assert.Equal(20 - 2 - 1, game.Bob.LifeTotal);
    }

    // CR 301.7a, 704.5f: the crewed Vehicle grows with the life its own ability costs and dies of the life gained.
    [Fact]
    public async Task TheLastRideFollowsItsControllersLifeWhileItIsACreature()
    {
        using var game = FourSeats();
        game.SetTurn(game.Alice);
        var ride = Put(game, game.Alice, "The Last Ride");
        Put(game, game.Alice, "Hill Giant");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Alice.SetLifeTotal(12);
        var abilities = ride.Abilities.OfType<ActivatedAbility>().ToList();
        var crew = abilities.Single(ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.BecomeCrewed });
        Assert.True(await game.ActivateAsync(game.Alice, crew));
        await game.ResolveAsync();
        Assert.Equal("1/1", Size(game, ride));
        game.AddMana(game.Alice, "{2}{B}");
        Assert.True(await game.ActivateAsync(game.Alice, abilities.Single(ability => ability != crew)));
        await game.ResolveAsync();
        Assert.Equal("3/3", Size(game, ride));
        game.Alice.GainLife(3);
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, ride.Zone);
    }

    // CR 604.3, 608.2h, 702.97a: the power it had in the graveyard as it was exiled, without itself and with the other one.
    [Fact]
    public async Task ScavengeUsesThePowerTheMycodraxLeftWith()
    {
        using var game = FourSeats();
        game.SetTurn(game.Alice);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var mycodrax = Put(game, game.Alice, "Boneyard Mycodrax", ZoneType.Graveyard);
        Assert.Equal((0, 0), mycodrax.CardPowerAndToughness());
        var second = Put(game, game.Alice, "Boneyard Mycodrax", ZoneType.Graveyard);
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        Assert.Equal((3, 3), mycodrax.CardPowerAndToughness());
        game.AddMana(game.Alice, "{4}{B}");
        Assert.True(await game.ActivateAsync(game.Alice, mycodrax.Abilities.OfType<ActivatedAbility>().Single(), bears));
        var left = mycodrax.Memory!.Of(mycodrax.Memory!.LatestPermanent(mycodrax.Ref.CardId)?.Ref ?? mycodrax.Ref);
        Assert.Null(left); // what is remembered of a card in a graveyard is no permanent
        game.Services.Zones.MoveCard(giant, ZoneType.Graveyard, ZoneType.Exile);
        game.Services.Zones.MoveCard(second, ZoneType.Graveyard, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(3, bears.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // CR 605.1a, 702.3: the Battlement counts itself, a creature that gained defender and none that lost it.
    [Fact]
    public async Task TheBattlementCountsWhoHasDefenderNow()
    {
        using var game = FourSeats();
        var battlement = (Creature)Put(game, game.Alice, "Overgrown Battlement");
        battlement.ClearSummoningSickness();
        Put(game, game.Bob, "Wall of Stone");
        Put(game, game.Alice, "Wall of Stone");
        game.Services.Effects.Register(AbilityEffects.LoseAll(Put(game, game.Alice, "Wall of Stone")));
        game.Services.Effects.Register(AbilityEffects.Grant(Put(game, game.Alice, "Grizzly Bears"), "Defender"));
        game.SetTurn(game.Alice);
        Assert.True(await game.ActAsync(game.Alice,
            new PriorityAction.ActivateManaAbility(battlement, battlement.Abilities.OfType<ManaAbility>().Single())));
        Assert.Equal(3, game.Alice.ManaPool.Total);
    }
}
