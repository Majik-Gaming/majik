using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.LayerMatrix;

/// <summary>
/// CR 613.8 — dependency between type-changing effects, read from a running game
/// (layer 4, CR 613.1d). The composed effects establish what the engine does; they give no card credit.
/// </summary>
[Trait("Category", "LayerMatrix")]
[LayerShadowed]
public sealed class Cr613TypeDependencyInAGameTests
{
    private static readonly ObjectFilter Creatures = ObjectFilter.Is(CardType.Creature);

    /// <summary>Setting land types takes the additive land's ability before it applies
    /// (CR 305.7, 613.8a), whichever entered first; when the setter leaves, it is back.</summary>
    [Theory]
    [InlineData("Urborg, Tomb of Yawgmoth", "Blood Moon", true, 2)]
    [InlineData("Urborg, Tomb of Yawgmoth", "Blood Moon", false, 4)]
    [InlineData("Urborg, Tomb of Yawgmoth", "Magus of the Moon", true, 4)]
    [InlineData("Urborg, Tomb of Yawgmoth", "Harbinger of the Seas", false, 2)]
    [InlineData("Yavimaya, Cradle of Growth", "Blood Moon", true, 4)]
    [InlineData("Yavimaya, Cradle of Growth", "Harbinger of the Seas", false, 2)]
    public void Rule613_8a_TheLandTypeSetterAppliesBeforeTheAdditiveLand(string additive, string setter, bool landFirst, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var added = additive.StartsWith("Urborg", StringComparison.Ordinal) ? CardSubtype.Swamp : CardSubtype.Forest;
        var set = setter == "Harbinger of the Seas" ? CardSubtype.Island : CardSubtype.Mountain;
        var plains = (Permanent)game.Place(game.Alice, "Plains");
        var vault = (Permanent)game.Place(game.Bob, "Mutavault");
        var printed = Mana(game, vault);
        var (first, second) = landFirst ? (additive, setter) : (setter, additive);
        var one = (Permanent)game.Enter(game.Alice, first);
        var two = (Permanent)game.Enter(game.Alice, second);
        var (land, moon) = landFirst ? (one, two) : (two, one);

        CurrentCharacteristics.Subtypes(plains).Should().BeEquivalentTo([CardSubtype.Plains]);
        CurrentCharacteristics.Subtypes(land).Should().BeEquivalentTo([set]);
        CurrentCharacteristics.Subtypes(vault).Should().BeEquivalentTo([set]);
        game.Services.Effects.Compute(land).Subtypes.Should().BeEquivalentTo([set]);
        game.Services.Effects.Compute(plains).Subtypes.Should().BeEquivalentTo([CardSubtype.Plains]);
        var colour = set == CardSubtype.Island ? "U" : "R";
        Mana(game, plains).Should().Equal("W");
        Mana(game, land).Should().Equal(colour);
        Mana(game, vault).Should().Equal(colour);

        game.Leave(moon, ZoneType.Exile);

        CurrentCharacteristics.Subtypes(plains).Should().BeEquivalentTo([CardSubtype.Plains, added]);
        CurrentCharacteristics.Subtypes(land).Should().BeEquivalentTo([added]);
        CurrentCharacteristics.Subtypes(vault).Should().BeEquivalentTo([added]);
        var extra = added == CardSubtype.Swamp ? "B" : "G";
        Mana(game, plains).Should().BeEquivalentTo(["W", extra]);
        Mana(game, land).Should().Equal(extra);
        Mana(game, vault).Should().BeEquivalentTo([.. printed, extra]);
    }

    private static List<string> Mana(TestGame game, Permanent land) =>
        EffectiveManaAbilities.For(land, game.Services.Effects).Select(m => m.ManaGenerated.ToString()!).ToList();

    /// <summary>The second effect's set depends on what the first adds (CR 613.8a), in both timestamp orders.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rule613_8a_AnEffectWaitsForTheOneThatAddsTheTypeItSelects(bool catsFirst)
    {
        using var game = new TestGame();
        var cat = (Permanent)game.Place(game.Alice, "Savannah Lions");
        var catsAreElves = Add(Creatures & ObjectFilter.Is(CardSubtype.Cat), CardSubtype.Elf);
        var elvesAreGoblins = Add(Creatures & ObjectFilter.Is(CardSubtype.Elf), CardSubtype.Goblin);
        Rule(game, catsFirst ? catsAreElves : elvesAreGoblins);
        Rule(game, catsFirst ? elvesAreGoblins : catsAreElves);

        CurrentCharacteristics.Subtypes(cat).Should().BeEquivalentTo([CardSubtype.Cat, CardSubtype.Elf, CardSubtype.Goblin]);
    }

    /// <summary>Each replacement changes what the other selects: a loop, which goes by timestamp (CR 613.8b).</summary>
    [Theory]
    [InlineData(true, CardSubtype.Goblin)]
    [InlineData(false, CardSubtype.Elf)]
    public void Rule613_8b_AnExchangeOfTypesIsALoop(bool goblinToElfFirst, CardSubtype both)
    {
        using var game = new TestGame();
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var goblin = (Permanent)game.Place(game.Alice, "Raging Goblin");
        var toElf = Replace(CardSubtype.Goblin, CardSubtype.Elf);
        var toGoblin = Replace(CardSubtype.Elf, CardSubtype.Goblin);
        Rule(game, goblinToElfFirst ? toElf : toGoblin);
        Rule(game, goblinToElfFirst ? toGoblin : toElf);

        CurrentCharacteristics.Subtypes(elf).Should().Contain(both).And.NotContain(Other(both));
        CurrentCharacteristics.Subtypes(goblin).Should().Contain(both).And.NotContain(Other(both));

        static CardSubtype Other(CardSubtype one) => one == CardSubtype.Elf ? CardSubtype.Goblin : CardSubtype.Elf;
    }

    /// <summary>An effect's parts apply together (CR 613.8a is about effects): removing Cat and
    /// adding it again changes nothing for "Cats are Elves too", so there is no dependency and
    /// the timestamps order the two.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rule613_8a_AGapBetweenThePartsOfOneEffectIsNoDependency(bool elvesFirst)
    {
        using var game = new TestGame();
        var cat = (Permanent)game.Place(game.Alice, "Savannah Lions");
        var catsAreElves = Add(Creatures & ObjectFilter.Is(CardSubtype.Cat), CardSubtype.Elf);
        var onlyCat = ContinuousEffectDef.Of(Selector.Permanents(Creatures),
            new LayerPart.Type(TypeChange.Remove(subtypes: [CardSubtype.Cat, CardSubtype.Elf])),
            new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Cat])));
        Rule(game, elvesFirst ? catsAreElves : onlyCat);
        Rule(game, elvesFirst ? onlyCat : catsAreElves);

        CardSubtype[] expected = elvesFirst ? [CardSubtype.Cat] : [CardSubtype.Cat, CardSubtype.Elf];
        CurrentCharacteristics.Subtypes(cat).Should().BeEquivalentTo(expected);
        game.Services.Effects.Compute(cat).Subtypes.Should().BeEquivalentTo(expected);
    }

    /// <summary>A payment names a mana ability by its place, so the abilities of the added types
    /// come in one order whether the ordered type pass or the full read answers (CR 305.6, 601.2h).</summary>
    [Fact]
    public void Rule305_6_TheAbilitiesOfAddedLandTypesKeepOneOrder()
    {
        using var game = new TestGame();
        var plains = (Permanent)game.Place(game.Alice, "Plains");
        var forest = (Permanent)game.Place(game.Bob, "Forest");
        TypeEffects.RegisterLandAnimation(game.Services.Effects, forest, null, 1, 1, false);
        game.Enter(game.Alice, "Leyline of the Guildpact");
        string[] order = ["W", "U", "B", "R", "G"];

        Mana(game, plains).Should().Equal(order);
        _ = game.Services.Effects.Compute(plains);
        Mana(game, plains).Should().Equal(order);
    }

    /// <summary>The ordered pass is run once for a state of the game, not once for each object
    /// read, and not at all where no type effect can change what another reads.</summary>
    [Fact]
    public void TheOrderedTypePassRunsOncePerStateAndOnlyWhereEffectsCanCollide()
    {
        using var game = new TestGame();
        var all = new List<Permanent>();
        for (var i = 0; i < 100; i++)
        {
            all.Add((Permanent)game.Place(game.Alice, "Plains"));
            all.Add((Permanent)game.Place(game.Bob, "Savannah Lions"));
        }
        game.Enter(game.Alice, "Glorious Anthem");
        game.Enter(game.Alice, "Urborg, Tomb of Yawgmoth");
        game.Enter(game.Alice, "Yavimaya, Cradle of Growth");
        ReadAll();
        game.Services.Effects.TypePasses.Should().Be(0, "neither additive land reads what the other changes");

        game.Enter(game.Alice, "Blood Moon");
        // The first reads settle the game (ability grants, sources wired on first touch).
        ReadAll();
        var settled = game.Services.Effects.TypePasses;
        settled.Should().BeGreaterThan(0).And.BeLessThan(10, "not once for each of 200 permanents");
        ReadAll();
        game.Services.Effects.TypePasses.Should().Be(settled);
        CurrentCharacteristics.Subtypes(all[0]).Should().BeEquivalentTo([CardSubtype.Plains]);

        game.Services.Effects.BumpGeneration();
        ReadAll();
        game.Services.Effects.TypePasses.Should().Be(settled + 1);

        void ReadAll()
        {
            foreach (var permanent in all)
            {
                _ = game.Services.Effects.EffectiveSubtypes(permanent);
                _ = game.Services.Effects.Compute(permanent);
            }
        }
    }

    /// <summary>Tezzeret's Touch gives its type change to the layers as a projection only. The board beside it is
    /// ordered by dependency all the same (CR 613.8a), and the artifact land it animates stays an Island creature.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rule613_8a_AnAttachedAnimationDoesNotTurnTheOrderOff(bool landFirst)
    {
        using var game = new TestGame();
        var plains = (Permanent)game.Place(game.Alice, "Plains");
        var citadel = (Permanent)game.Place(game.Alice, "Darksteel Citadel");
        var touch = (Permanent)game.Place(game.Alice, "Tezzeret's Touch");
        touch.AttachTo(citadel);
        game.Enter(game.Alice, landFirst ? "Yavimaya, Cradle of Growth" : "Harbinger of the Seas");
        game.Enter(game.Alice, landFirst ? "Harbinger of the Seas" : "Yavimaya, Cradle of Growth");

        CurrentCharacteristics.Subtypes(plains).Should().BeEquivalentTo([CardSubtype.Plains]);
        CurrentCharacteristics.Subtypes(citadel).Should().BeEquivalentTo([CardSubtype.Island]);
        CurrentCharacteristics.Types(citadel).Should().BeEquivalentTo([CardType.Artifact, CardType.Land, CardType.Creature]);
        game.Services.Effects.Compute(citadel).Types.Should().Contain(CardType.Creature);
        Mana(game, citadel).Should().Equal("U");
    }

    /// <summary>An effect that asks the live game while the ordered pass is captured gets an answer in timestamp
    /// order. It is not kept: the next read of that object is the ordered one (CR 613.8a).</summary>
    [Fact]
    public void Rule613_8a_AnAnswerGivenInsideThePassIsNotKept()
    {
        using var game = new TestGame();
        var plains = (Permanent)game.Place(game.Alice, "Plains");
        var lions = (Permanent)game.Place(game.Alice, "Savannah Lions");
        game.Enter(game.Alice, "Hivestone");
        game.Enter(game.Alice, "Urborg, Tomb of Yawgmoth");
        game.Enter(game.Alice, "Blood Moon");
        var asked = 0;
        game.Services.Effects.Register(new AsksTheLiveGame(lions, () => { asked++; _ = CurrentCharacteristics.Subtypes(plains); }));
        game.Services.Effects.BumpGeneration();

        _ = CurrentCharacteristics.Subtypes(lions);

        asked.Should().BeGreaterThan(0);
        CurrentCharacteristics.Subtypes(plains).Should().BeEquivalentTo([CardSubtype.Plains]);
    }

    /// <summary>A type effect that is not data: deciding on one object, it asks about another.</summary>
    private sealed class AsksTheLiveGame(Permanent about, Action asks) : ContinuousEffect
    {
        public override Layer Layer => Layer.Type;
        public override bool AppliesTo(Creature creature) => AppliesTo((Permanent)creature);
        public override bool AppliesTo(Permanent permanent)
        {
            if (ReferenceEquals(permanent, about)) asks();
            return false;
        }

        public override void Apply(CreatureCharacteristics chars) { }
    }

    private static ContinuousEffectDef Add(ObjectFilter these, CardSubtype subtype) =>
        ContinuousEffectDef.Of(Selector.Permanents(these), new LayerPart.Type(TypeChange.Add(subtypes: [subtype])));

    private static ContinuousEffectDef Replace(CardSubtype from, CardSubtype to) =>
        ContinuousEffectDef.Of(Selector.Permanents(Creatures & ObjectFilter.Is(from)),
            new LayerPart.Type(TypeChange.Remove(subtypes: [from])),
            new LayerPart.Type(TypeChange.Add(subtypes: [to])));

    /// <summary>A static type ability on a new bearer, so the bearers' timestamps follow the order of these calls.</summary>
    private static void Rule(TestGame game, ContinuousEffectDef def)
    {
        var bearer = (Permanent)game.Place(game.Alice, "Glorious Anthem");
        game.Services.Effects.Register(new DefinedStaticEffect(def, Layer.Type, bearer));
    }
}
