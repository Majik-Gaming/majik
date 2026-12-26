using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DistinctNameCountInAGameTests
{
    private const string Lands = "lands you control";
    private const string DistinctLands = "differently named " + Lands;

    [Theory]
    [InlineData("Awakened Amalgam", 2, 0)]
    [InlineData("Awakened Amalgam", 4, 0)]
    [InlineData("The Traveler", 2, 3)]
    [InlineData("The Traveler", 4, 3)]
    [SecondEffectCase]
    public void TheSizeFollowsTheCurrentNames(string name, int seats, int printedToughness)
    {
        using var game = Seats(seats);
        var effects = game.Services.Effects;
        var island = (Permanent)game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Island");
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Plains");
        var watcher = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        var ordinary = Assert.IsType<Quantity.CountOf>(CountNoun.Read(Lands, plural: true));
        Assert.Equal(3, LiveDefinition.Evaluate(ordinary, new(watcher, game.Alice, effects)));
        Holds(2);
        game.MoveOntoBattlefield(game.Alice, watcher);
        Holds(2);

        var copy = CopyEffects.RegisterCopy(effects, forest, island);
        Holds(1);
        var subtype = TypeEffects.AddSubtype(forest, CardSubtype.Forest);
        effects.Register(subtype);
        Holds(1);
        effects.Unregister(subtype);
        effects.Unregister(copy);
        Holds(2);

        var rename = new RenameLand(forest, "Island");
        effects.Register(rename);
        Assert.Equal("Island", Assert.Single(CardNames.Of(forest)));
        Assert.True(CurrentCharacteristics.HasSubtype(forest, CardSubtype.Forest));
        Holds(1);
        effects.Unregister(rename);
        Holds(2);

        var loseLand = On(forest, Layer.Type, new LayerPart.Type(TypeChange.Remove(types: [CardType.Land])));
        effects.Register(loseLand);
        Holds(1);
        effects.Unregister(loseLand);
        Holds(2);

        var extra = (Permanent)game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var nameless = ManifestEffect.ManifestCard(game.Alice, extra, game.Services.Zones);
        effects.Register(TypeEffects.AddType(nameless, CardType.Land));
        Assert.Empty(CardNames.Of(nameless));
        Holds(2);

        forest.ChangeController(game.Bob);
        Holds(1);
        var otherWatcher = (Creature)TokenFactory.CreateCopies(watcher, game.Bob, 1, game.Services.Zones).Single();
        Assert.Equal(2, otherWatcher.GetEffectivePower());
        forest.ChangeController(game.Alice);
        Holds(2);
        Assert.Equal(1, otherWatcher.GetEffectivePower());

        var thirdPlayer = seats == 4 ? game.Carol : game.Bob;
        var thirdLand = (Permanent)game.Place(thirdPlayer, "Mountain");
        thirdLand.ChangeController(game.Alice);
        Holds(3);
        if (seats == 4) game.Game.Leave(thirdPlayer, LeaveReason.Conceded);
        else game.Leave(thirdLand, ZoneType.Exile);
        Holds(2);

        game.Leave(forest, ZoneType.Exile);
        Holds(1);
        game.MoveOntoBattlefield(game.Alice, forest);
        Holds(2);
        game.Leave(watcher, ZoneType.Exile);
        Holds(2);

        void Holds(int expected)
        {
            var toughness = printedToughness == 0 ? expected : printedToughness;
            Assert.Equal(expected, watcher.GetEffectivePower());
            Assert.Equal(toughness, watcher.GetEffectiveToughness());
            if (watcher.Zone != ZoneType.Battlefield) return;
            var row = LegacyBoard.Capture(game.Game).Compute()[watcher.Ref];
            Assert.Equal((expected, toughness), (row.Power, row.Toughness));
        }
    }

    [Fact]
    public void TheSharedCountMeasuresNamesOnAnySupportedBattlefieldGroup()
    {
        const string artifacts = "differently named artifacts on the battlefield";
        var count = Assert.IsType<Quantity.DistinctOf>(CountNoun.Read(artifacts, plural: true, asItResolves: true));
        Assert.Equal(artifacts, CountNoun.Print(count, plural: true, asItResolves: true));
        const string attached = "differently named Auras attached to it";
        var worn = Assert.IsType<Quantity.DistinctOf>(CountNoun.Read(attached, plural: true));
        Assert.Equal(attached, CountNoun.Print(worn, plural: true));
        Assert.Null(CountNoun.Read(attached, plural: true, asItResolves: true));
        Assert.Null(CountNoun.Read(DistinctLands, plural: false));
        Assert.Null(CountNoun.Read("differently named cards in your graveyard", plural: true));
        Assert.Null(CountNoun.Read("lands with different names", plural: true));
        Assert.Null(CountNoun.Read("differently named attacking creatures you control", plural: true, asItResolves: true));

        using var game = Seats(4);
        var first = game.Place(game.Alice, "Sol Ring");
        game.Place(game.Bob, "Sol Ring");
        game.Place(game.Carol, "Sol Ring", ZoneType.Graveyard);
        game.Place(game.Carol, "Darksteel Citadel");
        var scope = new LiveScope((Permanent)first, game.Alice, game.Services.Effects);
        Assert.Equal(2, LiveDefinition.Evaluate(count, scope));
    }

    [Theory]
    [InlineData("Awakened Amalgam", "each ", "~'s power and toughness are each equal to ", true)]
    [InlineData("The Traveler", "power Strange new worlds ", "Strange new worlds \u2014 ~'s power is equal to ", false)]
    public void TheReaderPreservesTheAbilityWordAndThePrintedStars(string name, string prefix, string head, bool both)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new CountedSizeFamily();
        var made = Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(row).Card);
        var line = Assert.Single(made.Lines, l => l.Reading.Family == CountedSizeFamily.FamilyName);
        Assert.Equal(prefix + "the number of " + DistinctLands, line.Reading.Parameters);
        Assert.Equal(head + "the number of " + DistinctLands + ".", family.TryRender(line.Reading));
        var body = Assert.IsType<CountedPowerToughnessDef>(Assert.Single(line.Abilities));
        Assert.Equal(CountNoun.Read(DistinctLands, plural: true), body.Power);
        Assert.Equal(both ? body.Power : null, body.Toughness);
        Assert.Null(family.TryRender(line.Reading with
        {
            Parameters = prefix + "the number of differently named cards in your graveyard",
        }));
        Assert.Null(family.TryRender(line.Reading with
        {
            Parameters = "power Unproved ability word the number of " + DistinctLands,
        }));
    }

    [Fact]
    public void OneObjectWithTwoNamesCountsOnceAndAliasesRepresentTheSameName()
    {
        var names = new ObjectNames.DistinctCount();
        Assert.Equal(0, names.Value);
        names.Include(default);
        Assert.Equal(0, names.Value);
        names.Include(new("Island", "Forest"));
        names.Include(new("Forest", "Island"));
        Assert.Equal(1, names.Value);
        names.Include(new("island"));
        Assert.Equal(1, names.Value);
        names.Include(new("Swamp", "Mountain"));
        Assert.Equal(2, names.Value);
        names.Include(new("Assaultron Invader"));
        names.Include(new("Walking Ballista"));
        Assert.Equal(3, names.Value);
    }

    // CR 201.2b, 709.5: a Room with both doors unlocked has two names. Made a land, it is one land.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ALandWithTwoNamesIsOneLand(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Island");
        var watcher = (Creature)game.Place(game.Alice, "Awakened Amalgam");
        var room = (Permanent)game.Place(game.Alice, "Bottomless Pool // Locker Room");
        game.Services.Effects.Register(TypeEffects.AddType(room, CardType.Land));
        Holds(names: 0, size: 1);
        room.SetDoor(0, true);
        Holds(names: 1, size: 2);
        room.SetDoor(1, true);
        Holds(names: 2, size: 2);
        room.SetDoor(0, false);
        Holds(names: 1, size: 2);

        void Holds(int names, int size)
        {
            Assert.Equal(names, CardNames.Of(room).Count);
            Assert.Equal(size, watcher.GetEffectivePower());
            Assert.Equal(size, LegacyBoard.Capture(game.Game).Compute()[watcher.Ref].Power);
        }
    }

    // CR 712.8: a double-faced land has the name of the face that is up.
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    public async Task ADoubleFacedLandCountsByTheFaceThatIsUp(bool back, int size)
    {
        const string pathway = "Riverglide Pathway // Lavaglide Pathway";
        var table = LiveTable.Create(new Seat(Hand: [pathway], Battlefield: ["Awakened Amalgam", pathway, "Island"]), new());
        using var live = table.Facade;
        var watcher = (Creature)table.In(table.Alice, ZoneType.Battlefield, "Awakened Amalgam");
        var land = Assert.Single(table.Alice.Zones.Hand.GetCards()).InstanceId;
        Assert.Equal(2, watcher.GetEffectivePower());
        var played = false;
        await table.RunAsync(prompt =>
        {
            if (played || !table.AliceTurn || !table.IsMain || prompt.LegalActions is not { } legal) return null;
            played = true;
            return back ? new CastSpellCommand(land, [], null, null, legal.CastOptions!.Single(o => o.CardInstanceId == land).Id)
                : new PlayLandCommand(land);
        });
        Assert.Empty(table.Problems);
        Assert.Equal(3, table.Alice.Zones.Battlefield.CardsView.Count(card => CurrentCharacteristics.HasType((Card)card, CardType.Land)));
        Assert.Equal(size, watcher.GetEffectivePower());
    }

    private sealed class RenameLand(Permanent target, string name) : ContinuousEffect
    {
        public override Layer Layer => Layer.Text;
        public override bool AppliesTo(Creature creature) => AppliesTo((Permanent)creature);
        public override bool AppliesTo(Permanent permanent) => ReferenceEquals(permanent, target);
        public override void Apply(CreatureCharacteristics chars) => Apply((PermanentCharacteristics)chars);
        public override void Apply(PermanentCharacteristics chars) => chars.Name = name;
    }

    private static DefinedEffect On(Permanent target, Layer layer, LayerPart part) =>
        new(ContinuousEffectDef.Of(Selector.Source, part), layer, target, whileOnBattlefield: true);

    private static TestGame Seats(int seats) => new(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library),
        carol: seats == 4 ? new(Deck: ScenarioKit.Library) : null,
        dave: seats == 4 ? new(Deck: ScenarioKit.Library) : null, playersGame: true);
}
