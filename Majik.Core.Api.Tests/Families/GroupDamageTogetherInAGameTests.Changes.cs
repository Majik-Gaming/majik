using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What changes between the cast and the damage: who controls a target or a creature, what was paid, and what left
/// play this turn (CR 608.2b, 608.2h).</summary>
[WholeCards.OwnCardRows("what a copy, a payment, an exiled card and a full board change about the damage")]
public sealed partial class GroupDamageTogetherInAGameTests
{
    private static void Give(TestGame game, Permanent permanent, Player player)
    {
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(permanent, player));
    }

    private static async Task Cast(TestGame game, string mana, ICard spell, params object[] targets)
    {
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, spell, targets), spell.Name + " is not cast");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SimoonReadsTheGroupAsItResolves(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Simoon", ZoneType.Hand);
        var target = Other(game, seats);
        var stolen = Creature(game, target, "Stolen");
        var joined = Creature(game, game.Alice, "Joined");

        await Cast(game, "RG", spell, target);
        Give(game, stolen, game.Alice);
        Give(game, joined, target);
        var late = Creature(game, target, "Late");
        await game.ResolveAsync();

        Assert.Equal((0, 1, 1), (stolen.MarkedDamage, joined.MarkedDamage, late.MarkedDamage));
    }

    [Theory]
    [InlineData("stays", 4, 1, 0)]
    [InlineData("changes sides", 4, 0, 1)]
    [InlineData("leaves", 0, 0, 0)]
    [InlineData("phases out", 0, 0, 0)]
    public async Task ChandrasFuryFollowsThePlaneswalker(string change, int walkerLoss, int theirs, int carols)
    {
        using var game = Table(4);
        var spell = game.Place(game.Alice, "Chandra's Fury", ZoneType.Hand);
        var walker = Walker(game, game.Bob, "Walker");
        var bobs = Creature(game, game.Bob, "Bobs");
        var carol = Creature(game, game.Carol, "Carols");

        await Cast(game, "RRRRR", spell, walker);
        if (change == "changes sides") Give(game, walker, game.Carol);
        if (change == "leaves") game.Leave(walker, ZoneType.Exile);
        if (change == "phases out") using (game.Game.EnterScope()) walker.SetPhasedStatus(new(game.Bob.Id));
        await game.ResolveAsync();

        if (change != "leaves") Assert.Equal(30 - walkerLoss, walker.Counters.Count(CounterType.Loyalty));
        Assert.Equal((theirs, carols), (bobs.MarkedDamage, carol.MarkedDamage));
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SeismicWaveWithAnIllegalOpponentStillHitsItsOtherTarget(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Seismic Wave", ZoneType.Hand);
        var opponent = Other(game, seats);
        var both = Creature(game, opponent, "Both");
        var other = Creature(game, opponent, "Other");

        await Cast(game, "RRR", spell, both, opponent);
        game.Place(opponent, "Leyline of Sanctity");
        await game.ResolveAsync();

        Assert.Equal((2, 0), (both.MarkedDamage, other.MarkedDamage));
    }

    /// <summary>Converge counts what was paid: a cost increase too, and nothing for a copy (CR 601.2h, 707.10).</summary>
    [Fact]
    public async Task RadiantFlamesCountsATaxAndNothingForACopy()
    {
        using var game = Table(2);
        var spell = game.Place(game.Alice, "Radiant Flames", ZoneType.Hand);
        game.Place(game.Bob, "Thalia, Guardian of Thraben");
        var creature = Creature(game, game.Bob, "Creature");
        await Cast(game, "WUBR", spell);
        await game.ResolveAsync();
        Assert.Equal(4, creature.MarkedDamage);
    }

    [Theory]
    [InlineData("Radiant Flames", "WUR", 3)]
    [InlineData("Kaleidoscorch", "WR", 2)]
    public async Task ACopyOfAConvergeSpellDealsNothing(string name, string mana, int dealt)
    {
        using var game = Table(2);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var copier = game.Place(game.Alice, "Reverberate", ZoneType.Hand);
        var creature = Creature(game, game.Bob, "Creature");
        var hits = game.Record<DamageDealtEvent>();
        await Cast(game, mana, spell, name == "Kaleidoscorch" ? [creature] : []);
        await Cast(game, "RR", copier, game.Services.Stack.Top!);
        if (name == "Kaleidoscorch") game.Script(game.Alice).QueueTargets([creature]);
        await game.ResolveAsync();
        Assert.Equal(dealt, creature.MarkedDamage);
        Assert.Single(hits, hit => ReferenceEquals(hit.TargetCard, creature));
    }

    [Theory]
    [InlineData("WUBRG", 5)]
    [InlineData("RRRRR", 1)]
    public async Task KaleidoscorchCountsItsFlashbackPayment(string mana, int dealt)
    {
        using var game = Table(2);
        var spell = game.Place(game.Alice, "Kaleidoscorch", ZoneType.Graveyard);
        game.AddMana(game.Alice, mana);
        var way = new PriorityAction.CastSpell(spell, [], AlternativeCost: new Majik.Core.Costs.FlashbackAlternativeCost(
            Majik.Core.ValueObjects.ManaCost.Parse("{4}{R}")));
        game.Script(game.Alice).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(game.Alice, way));
        await game.ResolveAsync();
        Assert.Equal(20 - dealt, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Exile, spell.Zone);
    }

    private static Permanent Trinket(TestGame game, Player owner, string name, bool token = false)
    {
        var made = Fixture(game, owner, CardDefinition.Artifact(name, ""));
        if (token) made.MarkAsToken();
        return made;
    }

    /// <summary>An artifact that was exiled instead, one that came from a hand, and one of the turn before don't count.</summary>
    [Fact]
    public async Task StructuralAssaultCountsOnlyGraveyardsFromTheBattlefield()
    {
        using var game = Table(2);
        var spell = game.Place(game.Alice, "Structural Assault", ZoneType.Hand);
        var creature = Creature(game, game.Bob, "Creature");
        Trinket(game, game.Bob, "Exiled Instead");
        Trinket(game, game.Alice, "Mine");
        game.Place(game.Bob, "Rest in Peace");
        await Cast(game, "RRRRR", spell);
        await game.ResolveAsync();
        Assert.Equal(0, creature.MarkedDamage);
    }

    [Fact]
    public async Task TheArtifactCountLivesInACopiedGameAndEndsWithTheTurn()
    {
        using var game = Table(2);
        var spell = game.Place(game.Alice, "Structural Assault", ZoneType.Hand);
        var creature = Creature(game, game.Bob, "Creature");
        game.Leave(Trinket(game, game.Bob, "Earlier"), ZoneType.Graveyard);
        game.Leave(Trinket(game, game.Bob, "Token", token: true), ZoneType.Graveyard);
        Trinket(game, game.Alice, "Mine");
        await Cast(game, "RRRRR", spell);
        var fork = PutCountersCostInAGameTests.Fork(PutCountersCostInAGameTests.Fork(game.Game).Game);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(3, ((Permanent)fork.State.CardMap[creature.InstanceId]).MarkedDamage);
        Assert.Equal(0, creature.MarkedDamage);
        await game.ResolveAsync();
        Assert.Equal(3, creature.MarkedDamage);

        await game.RunTurnAsync(game.Bob);
        var again = game.Place(game.Alice, "Structural Assault", ZoneType.Hand);
        creature = Creature(game, game.Bob, "Fresh");
        game.SetTurn(game.Alice, turn: 3);
        Trinket(game, game.Alice, "Only");
        await Cast(game, "RRRRR", again);
        await game.ResolveAsync();
        Assert.Equal(1, creature.MarkedDamage);
    }

    /// <summary>A shield counter on an artifact creature goes for the destruction, so the damage arrives (ruling).</summary>
    [Fact]
    public async Task StructuralAssaultUsesUpAShieldCounterFirst()
    {
        using var game = Table(2);
        var spell = game.Place(game.Alice, "Structural Assault", ZoneType.Hand);
        var machine = Fixture(game, game.Bob, CardDefinition.Creature("Machine", "", 1, 30).WithType(CardType.Artifact));
        machine.Counters.Add(CounterType.Shield, 1);
        Trinket(game, game.Bob, "Falls");
        await Cast(game, "RRRRR", spell);
        await game.ResolveAsync();
        Assert.Equal((ZoneType.Battlefield, 0, 1), (machine.Zone, machine.Counters.Count(CounterType.Shield), machine.MarkedDamage));
    }

    /// <summary>The power the card had in the graveyard: one that counts itself there, and a negative one (CR 604.3, 107.1b).</summary>
    [Theory]
    [InlineData("Corpse Lunge", "Boneyard Wurm", 3)]
    [InlineData("Corpse Explosion", "Boneyard Wurm", 3)]
    [InlineData("Corpse Lunge", "Char-Rumbler", 0)]
    [InlineData("Corpse Explosion", "Char-Rumbler", 0)]
    [InlineData("Corpse Lunge", "Hill Giant", 3)]
    public async Task TheExiledCardsPowerIsTheOneItHadInTheGraveyard(string name, string paid, int dealt)
    {
        using var game = Table(2);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var exiled = game.Place(game.Alice, paid, ZoneType.Graveyard);
        if (paid == "Boneyard Wurm")
        {
            game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
            game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        }
        var creature = Creature(game, game.Bob, "Creature");
        game.Script(game.Alice).QueueChoice(offered => [offered.Single(card => ReferenceEquals(card, exiled))]);
        await Cast(game, "BRR", spell, name == "Corpse Lunge" ? [creature] : []);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, exiled.Zone);
        Assert.Equal(dealt, creature.MarkedDamage);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFoodOrEquipmentThatIsACreatureCountsTwice(int seats)
    {
        using var game = Table(seats);
        foreach (var (name, subtype) in new[] { ("Hobbit's Sting", CardSubtype.Food), ("Slash of Light", CardSubtype.Equipment) })
        {
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            var mine = Fixture(game, game.Alice, CardDefinition.Creature(name + " both", "", 1, 1).WithType(CardType.Artifact).WithSubtype(subtype));
            var plain = Creature(game, game.Alice, "Plain " + name);
            Fixture(game, game.Bob, CardDefinition.Artifact("Not yours " + name, "").WithSubtype(subtype));
            var target = Creature(game, Other(game, seats), "Target " + name);
            await Cast(game, "WW", spell, target);
            game.Leave(plain, ZoneType.Exile);
            await game.ResolveAsync();
            Assert.Equal(2, target.MarkedDamage);
            game.Leave(mine, ZoneType.Exile);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WarReportCountsEveryCreatureAndEveryArtifact(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "War Report", ZoneType.Hand);
        game.Place(game.Bob, "Ornithopter");
        Creature(game, Other(game, seats), "Theirs");
        Creature(game, game.Alice, "Mine");
        Trinket(game, game.Alice, "Trinket");
        await Cast(game, "WWWW", spell);
        await game.ResolveAsync();
        Assert.Equal(25, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task FanaticOfMogisCountsItselfOnlyWhileItIsThere(int seats, bool gone)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Mons's Goblin Raiders");
        var fanatic = (Permanent)game.Place(game.Alice, "Fanatic of Mogis", ZoneType.Hand);
        await Cast(game, "RRRR", fanatic);
        using (game.Game.EnterScope())
        {
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, player => game.Script(player), game.Context());
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        }
        if (gone) game.Leave(fanatic, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.All(game.Players.Skip(1), player => Assert.Equal(gone ? 19 : 18, player.LifeTotal));
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    /// <summary>A permanent that comes back was not cast: no mana was spent on this object (CR 400.7, 601.2h).</summary>
    [Fact]
    public async Task RadiantEpicureThatReturnsDrainsNothing()
    {
        using var game = Table(2);
        var epicure = (Permanent)game.Place(game.Alice, "Radiant Epicure", ZoneType.Hand);
        var blink = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        await Cast(game, "WUBRG", epicure);
        await game.ResolveAsync();
        Assert.Equal((25, 15), (game.Alice.LifeTotal, game.Bob.LifeTotal));
        await Cast(game, "W", blink, epicure);
        await game.ResolveAsync();
        Assert.Equal((25, 15), (game.Alice.LifeTotal, game.Bob.LifeTotal));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 2)]
    [InlineData(4, 5)]
    public async Task SinuousBenthisaurLooksAtAsManyCardsAsCaves(int seats, int caves)
    {
        using var game = Table(seats);
        var cave = CardDefinition.Land("Fixture Cave").WithSubtype(CardSubtype.Cave);
        for (var i = 0; i < caves; i++)
            game.Place(game.Alice, DefinitionBuild.Build(cave.Build(), game.Alice), i % 2 == 0 ? ZoneType.Battlefield : ZoneType.Graveyard);
        Fixture(game, game.Bob, cave);
        game.Place(game.Bob, DefinitionBuild.Build(cave.Build(), game.Bob), ZoneType.Graveyard);
        var beast = game.Place(game.Alice, "Sinuous Benthisaur", ZoneType.Hand);
        var library = game.Alice.Zones.Library.GetCards().ToArray();
        await Cast(game, "UUUUUU", beast);
        await game.ResolveAsync();
        var hand = game.Alice.Zones.Hand.GetCards().ToArray();
        Assert.Equal(Math.Min(2, caves), hand.Length);
        var after = game.Alice.Zones.Library.GetCards().ToArray();
        Assert.Equal(library.Length - hand.Length, after.Length);
        Assert.All(hand, card => Assert.Contains(card, library.Take(caves)));
        Assert.Equal(library.Skip(caves), after.Take(library.Length - caves));
    }

    /// <summary>An animated planeswalker that is both of Searing Blaze's targets is dealt both amounts as one hit.</summary>
    [Fact]
    public async Task OneObjectInBothTargetsIsDealtTheSum()
    {
        using var game = Table(2);
        game.SetTurn(game.Alice);
        var walker = Fixture(game, game.Bob, CardDefinition.Creature("Walking Walker", "", 1, 30).WithType(CardType.Planeswalker));
        walker.Counters.Add(CounterType.Loyalty, 30);
        var spell = game.Place(game.Alice, "Searing Blaze", ZoneType.Hand);
        var hits = game.Record<DamageDealtEvent>();
        await Cast(game, "RR", spell, walker, walker);
        await game.ResolveAsync();
        Assert.Equal(28, walker.Counters.Count(CounterType.Loyalty));
        Assert.Equal(2, Assert.Single(hits).Amount);
    }

    /// <summary>A human seat's automatic payment takes the most colors, and it may still name fewer (CR 601.2g).</summary>
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public async Task APlayerMayPayRadiantFlamesWithFewerColors(bool fewer, int dealt)
    {
        using var game = Table(2);
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "Radiant Flames", ZoneType.Hand);
        var lands = new[] { "Mountain", "Mountain", "Mountain", "Plains", "Island" }.Select(land => game.Place(game.Alice, land)).ToArray();
        var creature = Creature(game, game.Bob, "Creature");
        game.Script(game.Alice).QueueMana(request => fewer ? request.AnswerFrom(lands.Take(3).ToArray())
            : Majik.Core.Payments.PaymentAnswer.Proposed);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        Assert.Equal(dealt, creature.MarkedDamage);
    }

    // Wordings one step away from the printed ones mean something else, so they stay unread.
    [Theory]
    [InlineData("Fixture deals 1 damage to each creature target player doesn't control.")]
    [InlineData("Fixture deals 1 damage to each creature that player controls.")]
    [InlineData("Fixture deals 4 damage to target player and 1 damage to each creature that player or that planeswalker's controller controls.")]
    [InlineData("Fixture deals 4 damage to target player or planeswalker and 1 damage to each creature that player controls.")]
    [InlineData("Fixture deals 4 damage to target creature and 1 damage to each creature that player controls.")]
    [InlineData("Fixture deals 4 damage to target creature and 2 damage to each other creature.")]
    [InlineData("Fixture deals 1 damage to each creature and an additional 1 additional damage to each green creature.")]
    [InlineData("Fixture deals 1 damage to each creature and 1 damage to you and each player.")]
    [InlineData("Fixture deals 1 damage to each creature for each Equipment attached to that creature.")]
    [InlineData("Fixture deals damage equal to the exiled card's toughness to each creature.")]
    public void ANearMissStaysUnread(string text) => Assert.Null(new Majik.Core.CardText.Families.InstructionSpellFamily().Read(
        new CardEntity { Name = "Fixture", TypeLine = "Sorcery", ManaCost = "{4}", OracleText = text }, text));
}
