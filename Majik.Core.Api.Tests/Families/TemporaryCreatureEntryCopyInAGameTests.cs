using System.Collections.Frozen;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(TemporaryCreatureEntryCopyFamily))]
[PlaysFamily(TemporaryCreatureEntryCopyFamily.FamilyName)]
public sealed class TemporaryCreatureEntryCopyInAGameTests
{
    internal const string Mirror = "Cursed Mirror";
    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;

    public static TheoryData<string> Cards() => FamilyRegistry.Reader<TemporaryCreatureEntryCopyFamily>().Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimLetsTheCasterChooseACreatureFromAnySeatAndAttackAtOnce(string name)
    {
        using var game = new TestGame(carol: new());
        var own = game.Place(game.Alice, "Grizzly Bears");
        var other = game.Place(game.Bob, "Hill Giant");
        var ineligible = game.Place(game.Bob, "Mind Stone");
        var chosen = (Permanent)game.Place(game.Carol, "Slippery Bogle");
        var buried = game.Place(game.Carol, "Llanowar Elves", ZoneType.Graveyard);
        using (game.Game.EnterScope())
        {
            chosen.Tap();
            chosen.Counters.Add(CounterType.PlusOnePlusOne, 1);
        }
        var offers = new List<IReadOnlyList<ICard>>();
        game.Script(game.Alice).QueueFromPile(cards =>
        {
            offers.Add(cards);
            return chosen;
        });
        var targeting = game.Record<TargetsChosenEvent>();

        var mirror = await Cast(game, game.Alice, name);

        offers.Should().ContainSingle().Which.Should().BeEquivalentTo([own, other, chosen]);
        offers[0].Should().NotContain([ineligible, buried]);
        targeting.Should().BeEmpty();
        AssertCreatureCopy(game, mirror, "Slippery Bogle");
        mirror.Controller.Should().BeSameAs(game.Alice);
        mirror.IsTapped.Should().BeFalse();
        mirror.GetEffectivePower().Should().Be(1);
        mirror.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        chosen.GetEffectivePower().Should().Be(2);
        CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, game.Services.Effects).Should().Contain(mirror);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheCompleteCardIsAdmittedInCommander(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        DeckListEntry[] deck = [new("Eshki, Temur's Roar", 1, IsCommander: true), new(Mirror, 1), new("Mountain", 98)];
        CardPlayability.RefusedIn([Mirror], repository, seats).Should().BeEmpty();
        DeckCheck.Problems(deck, [], GameFormat.Commander, repository, seats).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePrintedManaAbilityWorksWhenThereIsNoCopy(bool hasCandidate)
    {
        using var game = new TestGame();
        if (hasCandidate) game.Place(game.Bob, "Hill Giant");
        var asks = 0;
        game.Script(game.Alice).QueueFromPile(_ =>
        {
            asks++;
            return null;
        });

        var mirror = await Cast(game, game.Alice);

        asks.Should().Be(hasCandidate ? 1 : 0);
        AssertPrinted(game, mirror);
        await Tap(game, game.Alice, mirror, "R");
    }

    [Fact]
    public async Task ATemporaryCopyGainsTheCopiedEntryTriggerAndLosesItsAbilitiesInCleanup()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Island"]));
        var source = game.Place(game.Bob, "Spirited Companion");
        game.Script(game.Alice).QueueFromPile(_ => source);
        var draws = game.Record<CardDrawnEvent>();
        var enters = game.Record<CardMovedEvent>();

        var mirror = await Cast(game, game.Alice);
        var named = mirror.Ref;
        AssertCreatureCopy(game, mirror, "Spirited Companion");
        draws.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        game.Alice.Zones.Hand.CardsView.Should().ContainSingle();
        game.Bob.Zones.Hand.CardsView.Should().BeEmpty();

        game.Services.Effects.ExpireEndOfTurn();

        AssertPrinted(game, mirror);
        mirror.Ref.Should().Be(named);
        enters.Where(move => move.Card == mirror && move.ToZone == ZoneType.Battlefield).Should().ContainSingle();
        draws.Should().ContainSingle();
        await Tap(game, game.Alice, mirror, "R");
    }

    [Fact]
    public async Task HasteUsesCopiedCharacteristicsAndTheCopiedTapAbilityCanBeUsedThatTurn()
    {
        using var game = new TestGame();
        var source = game.Place(game.Bob, "Llanowar Elves");
        game.Script(game.Alice).QueueFromPile(_ => source);
        var mirror = await Cast(game, game.Alice);
        AssertCreatureCopy(game, mirror, "Llanowar Elves");

        var dressDown = game.Place(game.Bob, "Dress Down");
        mirror.HasEffectiveKeyword("Haste").Should().BeFalse();
        game.Leave(dressDown, ZoneType.Graveyard);
        mirror.HasEffectiveKeyword("Haste").Should().BeTrue();
        await Tap(game, game.Alice, mirror, "G");
        mirror.Untap();

        game.Services.Effects.ExpireEndOfTurn();
        AssertPrinted(game, mirror);
        var red = Assert.Single(mirror.Abilities.OfType<ManaAbility>());
        red.ManaGenerated.Should().Be(ManaCost.Parse("R"));
    }

    [Fact]
    public async Task ACopyOfTheTemporaryCreatureKeepsItsHasteAfterTheMirrorExpires()
    {
        using var game = new TestGame(carol: new());
        var source = game.Place(game.Carol, "Grizzly Bears");
        game.Script(game.Alice).QueueFromPile(_ => source);
        var mirror = await Cast(game, game.Alice);
        game.Leave(source, ZoneType.Exile);
        game.Script(game.Bob).QueueFromPile(_ => mirror);
        var clone = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        AssertCreatureCopy(game, clone, "Grizzly Bears");

        game.Services.Effects.ExpireEndOfTurn();

        AssertPrinted(game, mirror);
        AssertCreatureCopy(game, clone, "Grizzly Bears");
        clone.GetEffectivePower().Should().Be(2);
        clone.HasEffectiveKeyword("Haste").Should().BeTrue();
    }

    [Fact]
    public async Task ACopyOfThePrintedArtifactCanApplyItsOwnTemporaryReplacement()
    {
        using var game = new TestGame();
        var printed = game.Place(game.Bob, Mirror);
        var creature = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(cards => Assert.Single(cards, card => ReferenceEquals(card, printed)));
        game.Script(game.Alice).QueueFromPile(cards => Assert.Single(cards, card => ReferenceEquals(card, creature)));

        var steel = (Permanent)await game.EnterAsync(game.Alice, "Sculpting Steel");
        AssertCreatureCopy(game, steel, "Hill Giant");

        game.Services.Effects.ExpireEndOfTurn();

        AssertPrinted(game, steel);
        await Tap(game, game.Alice, steel, "R");
    }

    [Fact]
    public async Task AnAnimatedPermanentQualifiesButItsAnimationIsOutsideItsCopiableValues()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Bob, "Island");
        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(TypeEffects.Animation(source, [CardSubtype.Elemental], keywords: ["Flying"]));
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(source, 4, 4, untilEndOfTurn: true));
        }
        game.Script(game.Alice).QueueFromPile(cards => Assert.Single(cards, card => ReferenceEquals(card, source)));

        var mirror = await Cast(game, game.Alice);

        var actual = game.Services.Effects.Compute(mirror);
        actual.Name.Should().Be("Island");
        actual.Types.Should().Equal(CardType.Land);
        actual.Subtypes.Should().Equal(CardSubtype.Island);
        mirror.HasEffectiveKeyword("Flying").Should().BeFalse();
        mirror.HasEffectiveKeyword("Haste").Should().BeTrue();
        game.Services.Effects.ExpireEndOfTurn();
        AssertPrinted(game, mirror);
    }

    [Fact]
    public async Task ACreatureEnteringInTheSameEventIsOutsideTheCopyOffer()
    {
        using var game = new TestGame();
        var alreadyThere = game.Place(game.Bob, "Grizzly Bears");
        var simultaneous = game.Place(game.Bob, "Hill Giant", ZoneType.Hand);
        var mirror = (Permanent)game.Place(game.Alice, Mirror, ZoneType.Hand);
        game.Script(game.Alice).QueueFromPile(cards =>
        {
            cards.Should().Equal(alreadyThere);
            return alreadyThere;
        });

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync(
                [new(simultaneous, ZoneType.Battlefield, game.Bob), new(mirror, ZoneType.Battlefield, game.Alice)],
                ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), null));

        simultaneous.Zone.Should().Be(ZoneType.Battlefield);
        AssertCreatureCopy(game, mirror, "Grizzly Bears");
    }

    [Fact]
    public async Task CopiesInNestedForksExpireIndependentlyAndABlinkCreatesANewObject()
    {
        using var game = new TestGame(carol: new());
        var source = game.Place(game.Carol, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(_ => source);
        var mirror = await Cast(game, game.Alice);
        var copiedObject = mirror.Ref;
        var fork = Copy(game.Game, supplied: true);
        var child = Copy(fork.Game, supplied: false);

        using (child.Game.EnterScope()) child.Game.Services.Effects.ExpireEndOfTurn();
        var childMirror = Forked(child, mirror);
        childMirror.Ref.Should().Be(copiedObject);
        child.Game.Services.Effects.Compute(childMirror).Name.Should().Be(Mirror);
        childMirror.HasEffectiveKeyword("Haste").Should().BeFalse();
        Assert.Single(childMirror.Abilities.OfType<ManaAbility>()).ManaGenerated.Should().Be(ManaCost.Parse("R"));
        var parentMirror = Forked(fork, mirror);
        fork.Game.Services.Effects.Compute(parentMirror).Name.Should().Be("Hill Giant");
        parentMirror.HasEffectiveKeyword("Haste").Should().BeTrue();
        AssertCreatureCopy(game, mirror, "Hill Giant");

        game.Leave(mirror, ZoneType.Exile);
        game.Script(game.Alice).QueueFromPile(_ => null);
        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardAsync(mirror, ZoneType.Exile, ZoneType.Battlefield,
                ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), null), game.Alice);

        mirror.Ref.Should().NotBe(copiedObject);
        AssertPrinted(game, mirror);
        await Tap(game, game.Alice, mirror, "R");
    }

    [Fact]
    public async Task TheCastSpellInASuppliedStackForkKeepsItsOwnEntryChoice()
    {
        using var game = new TestGame(carol: new());
        var source = game.Place(game.Carol, "Hill Giant");
        var mirror = (Permanent)await ScenarioKit.Cast(game, game.Alice, Mirror, "2R");
        var fork = Copy(game.Game, supplied: true);
        var chosen = new ScriptedAgent { PlainAnswers = true };
        var asks = 0;
        chosen.QueueFromPile(cards =>
        {
            asks++;
            return Assert.Single(cards, card => ReferenceEquals(card, fork.State.CardMap[source.InstanceId]));
        });

        using (fork.Game.EnterScope())
            await fork.Game.Services.Resolver.ResolveTopAsync(fork.Game.Services.Stack, _ => chosen);

        asks.Should().Be(1);
        var forkedMirror = Forked(fork, mirror);
        forkedMirror.Zone.Should().Be(ZoneType.Battlefield);
        fork.Game.Services.Effects.Compute(forkedMirror).Name.Should().Be("Hill Giant");
        forkedMirror.HasEffectiveKeyword("Haste").Should().BeTrue();

        mirror.Zone.Should().Be(ZoneType.Stack);
        game.Script(game.Alice).QueueFromPile(_ => null);
        await game.ResolveAsync();
        AssertPrinted(game, mirror);
        forkedMirror.Ref.Should().Be(mirror.Ref);
    }

    private static SandboxGame Copy(Majik.Core.Game.Game game, bool supplied) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            supplied ? game.Services.Stack : null, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static Permanent Forked(SandboxGame fork, Permanent original) =>
        (Permanent)fork.State.CardMap[original.InstanceId];

    private static async Task<Permanent> Cast(TestGame game, Player player, string name = Mirror)
    {
        var spell = (Permanent)await ScenarioKit.Cast(game, player, name, "2R");
        await game.ResolveAsync();
        return spell;
    }

    private static void AssertCreatureCopy(TestGame game, Permanent mirror, string name)
    {
        var actual = game.Services.Effects.Compute(mirror);
        actual.Name.Should().Be(name);
        actual.Types.Should().Contain(CardType.Creature);
        mirror.HasEffectiveKeyword("Haste").Should().BeTrue();
        mirror.Abilities.OfType<ManaAbility>().Should().NotContain(ability => ability.ManaGenerated == ManaCost.Parse("R"));
    }

    private static void AssertPrinted(TestGame game, Permanent mirror)
    {
        var actual = game.Services.Effects.Compute(mirror);
        actual.Name.Should().Be(Mirror);
        actual.Types.Should().Equal(CardType.Artifact);
        mirror.HasEffectiveKeyword("Haste").Should().BeFalse();
        Assert.Single(mirror.Abilities.OfType<ManaAbility>()).ManaGenerated.Should().Be(ManaCost.Parse("R"));
    }

    private static async Task Tap(TestGame game, Player player, Permanent permanent, string mana)
    {
        var ability = Assert.Single(permanent.Abilities.OfType<ManaAbility>());
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(permanent, ability))).Should().BeTrue();
        permanent.IsTapped.Should().BeTrue();
        player.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(mana)));
    }
}
