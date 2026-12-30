using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"... if it's blue" (CR 115.1, 608.2c), and the modes of the printed cards that name a group or make a token.</summary>
public sealed class ModeAndColorLinesInAGameTests
{
    // Any spell is a legal target; only a blue one is countered.
    [Theory]
    [InlineData("Opt", "U", true)]
    [InlineData("Shock", "R", false)]
    public async Task PyroblastCountersASpellOnlyIfItIsBlue(string name, string mana, bool countered)
    {
        using var game = new TestGame(playersGame: true);
        game.SetTurn(game.Bob);
        var theirs = game.Place(game.Bob, name, ZoneType.Hand);
        game.AddMana(game.Bob, mana);
        game.Script(game.Bob).OtherTargets = _ => [game.Alice];
        (await game.CastAsync(game.Bob, theirs)).Should().BeTrue();
        var onStack = game.Services.Stack.Top!;
        var counters = game.Record<SpellCounteredEvent>();
        var blast = game.Place(game.Alice, "Pyroblast", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        game.Script(game.Alice).QueueMode(0);
        (await game.CastAsync(game.Alice, blast, onStack)).Should().BeTrue("any spell may be targeted (CR 115.1)");

        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        counters.Any(e => e.CounteredSpell == onStack && e.CounteringController == game.Alice).Should().Be(countered);
        game.Alice.LifeTotal.Should().Be(name == "Shock" ? 18 : 20);
    }

    // CR 115.1, 608.2b: a permanent that is not blue is a legal target and is left as it is.
    [Fact]
    public async Task PyroblastLeavesAPermanentThatIsNotBlue()
    {
        using var game = new TestGame(playersGame: true);
        game.SetTurn(game.Alice);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var blast = game.Place(game.Alice, "Pyroblast", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        game.Script(game.Alice).QueueMode(1);

        (await game.CastAsync(game.Alice, blast, bears)).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Battlefield);
        blast.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 202.3: mana value 3 goes and 4 stays, the caster's artifacts too.
    [Fact]
    public async Task BrotherhoodsEndDestroysSmallArtifactsOfEveryPlayer()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var mine = game.Place(game.Alice, "Mind Stone");
        var three = game.Place(game.Bob, "Manalith");
        var four = game.Place(game.Bob, "Hedron Archive");
        var bears = game.Place(game.Bob, "Grizzly Bears");

        await Cast(game, "Brotherhood's End", 1, "1RR");

        mine.Zone.Should().Be(ZoneType.Graveyard);
        three.Zone.Should().Be(ZoneType.Graveyard);
        four.Zone.Should().Be(ZoneType.Battlefield);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 120.3c: damage to a planeswalker takes its loyalty.
    [Fact]
    public async Task BrotherhoodsEndDamagesEachCreatureAndPlaneswalker()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var jace = (Planeswalker)game.Enter(game.Bob, "Jace, Architect of Thought");
        var stone = game.Place(game.Bob, "Mind Stone");

        await Cast(game, "Brotherhood's End", 0, "1RR");

        mine.Zone.Should().Be(ZoneType.Graveyard);
        jace.Loyalty.Should().Be(1);
        stone.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task WarpingWailsScionGivesColorlessManaWhenSacrificed()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);

        await Cast(game, "Warping Wail", 2, "1C");

        var scion = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Should().ContainSingle().Subject;
        scion.IsToken.Should().BeTrue();
        scion.HasSubtype(CardSubtype.Eldrazi).Should().BeTrue();
        scion.HasSubtype(CardSubtype.Scion).Should().BeTrue();
        (scion.GetEffectivePower(), scion.GetEffectiveToughness()).Should().Be((1, 1));
        var mana = scion.Abilities.OfType<IManaAbility>().Single();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(scion, mana))).Should().BeTrue();
        scion.Zone.Should().NotBe(ZoneType.Battlefield);
        game.Alice.ManaPool.Total.Should().Be(1);
        game.Alice.ManaPool.Colorless.Should().Be(1);
    }

    // "Power or toughness 4 or greater" is either one, as they are now (CR 208, 601.2c).
    [Fact]
    public async Task RepelCalamityTargetsACreatureLargeInEitherWay()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var strong = game.Place(game.Bob, "Ball Lightning");
        var sturdy = game.Place(game.Bob, "Wall of Omens");
        game.Place(game.Bob, "Watchwolf");
        var offered = new List<object>();
        game.Script(game.Alice).OtherTargets = request =>
        {
            offered.AddRange(request.LegalCandidates!);
            return [sturdy];
        };
        var calamity = game.Place(game.Alice, "Repel Calamity", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");

        (await game.CastAsync(game.Alice, calamity)).Should().BeTrue();
        await game.ResolveAsync();

        offered.Should().BeEquivalentTo(new object[] { strong, sturdy }, "Watchwolf is 3/3");
        sturdy.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 702.164, 509.1b: the Mites have toxic 1 and can't block.
    [Fact]
    public async Task ChargeOfTheMitesMakesMitesThatPoisonAndCannotBlock()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var attacker = (Creature)game.Place(game.Bob, "Grizzly Bears");

        await Cast(game, "Charge of the Mites", 1, "2W");

        var mites = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().ToArray();
        mites.Should().HaveCount(2).And.OnlyContain(mite => mite.IsToken
            && mite.HasSubtype(CardSubtype.Phyrexian) && mite.HasSubtype(CardSubtype.Mite)
            && mite.HasType(CardType.Artifact) && mite.HasEffectiveKeyword("Toxic") && CombatAbilities.GetToxic(mite) == 1);
        using var scope = game.Game.EnterScope();
        mites.Should().OnlyContain(mite => !BlockLegality.CanBlock(mite, attacker, game.Services.Effects));
    }

    private static async Task Cast(TestGame game, string name, int mode, string mana)
    {
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueMode(mode);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
    }
}
