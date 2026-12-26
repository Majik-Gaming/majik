using FluentAssertions;
using FluentAssertions.Execution;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Combat;
using Majik.Core.Services;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DragonSpendHasteProof : WholeLineProof<DragonSpendHasteFamily>
{
    protected override CardEntity Host(LineReading node) =>
        new() { Name = "Mana Fixture", TypeLine = "Artifact", OracleText = Family.TryRender(node) };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Artifact("Mana Fixture", "");
        if (!omitLine) definition.WithAbility(Family.Define(node)!.Value.Single());
        var source = (Permanent)scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
        if (source.Abilities.OfType<ManaAbility>().Any())
            await CarnelianOrbInAGameTests.Tap(scene.Game, scene.You, source);
        else
            scene.Game.AddMana(scene.You, "C");
        var card = (Permanent)scene.Game.Place(scene.You, CarnelianOrbInAGameTests.Dragon, ZoneType.Hand);
        (await scene.Game.CastAsync(scene.You, card)).Should().BeTrue();
        await scene.Game.ResolveAsync();
        scene.Facts["creature"] = card;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var card = (Permanent)scene.Facts["creature"]!;
        card.Zone.Should().Be(ZoneType.Battlefield);
        card.HasEffectiveKeyword("Haste").Should().BeTrue();
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "G;Dragon" };
        yield return node with { Parameters = "R;Goblin" };
        yield return node with { Parameters = "R" };
    }
}

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(DragonSpendHasteFamily.FamilyName)]
public sealed class CarnelianOrbInAGameTests
{
    internal const string Orb = "Carnelian Orb of Dragonkind";
    internal const string Dragon = "Universal Automaton";
    private const string Family = "line." + DragonSpendHasteFamily.FamilyName;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static TheoryData<string> Cards => new DragonSpendHasteFamily().Cards();

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline)]
    public async Task ThePrintedReadingPaysForItsCreatureAndGrantsHaste()
    {
        var proof = ProofRunner.For(new DragonSpendHasteProof());
        var reading = proof.Cases.Cast<LineReading>().Should().ContainSingle().Which;
        await proof.Baseline(reading);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EachNamedCardUsesItsOwnManaBeforeCleanup(string name)
    {
        using var game = new TestGame(bob: new(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, name);
        await Tap(game, game.Alice, source);
        var creature = await CastUsing(game, game.Alice, source.Ref);
        creature.HasSummoningSickness.Should().BeTrue();
        creature.HasEffectiveKeyword("Haste").Should().BeTrue();
        BlockLegality.CanAttack(creature, out _).Should().BeTrue();

        await game.RunTurnAsync(game.Bob);
        creature.HasEffectiveKeyword("Haste").Should().BeFalse("the existing cleanup path ended the grant");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheWholeCardIsAdmittedAndPlayedAtStrictTables(int seats)
    {
        CardPlayability.RefusedIn([Orb], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var source = (Permanent)await ScenarioKit.Cast(game, caster, Orb, "2R");
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        await Tap(game, caster, source);
        var creature = await CastUsing(game, caster, source.Ref);
        creature.Controller.Should().Be(caster);
        creature.HasEffectiveKeyword("Haste").Should().BeTrue();
        game.Players.Should().OnlyContain(player => player.ManaPool.IsEmpty);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange)]
    [ProvesFamily(Family, Scenario.ThreeSeats)]
    public async Task TheThirdSeatUsesManaMadeByAnOrbOwnedByAnotherPlayer()
    {
        using var game = new TestGame(carol: new());
        var source = ScenarioKit.Steal(game, game.Bob, game.Carol, Orb);
        game.SetTurn(game.Carol);
        await Tap(game, game.Carol, source);
        var creature = await CastUsing(game, game.Carol, source.Ref);
        creature.HasEffectiveKeyword("Haste").Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        game.Bob.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy)]
    public async Task ACopyOfTheManaSourceMakesItsOwnTaggedManaButACreatureCopyDoesNotCopyHaste()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, Orb);
        var copy = TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones).Single();
        await Tap(game, game.Alice, copy);
        var dragon = await CastUsing(game, game.Alice, copy.Ref);
        var token = TokenFactory.CreateCopies(dragon, game.Bob, zones: game.Services.Zones).Single();
        dragon.HasEffectiveKeyword("Haste").Should().BeTrue();
        token.HasEffectiveKeyword("Haste").Should().BeFalse();
        original.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(Dragon, null, false)]
    [InlineData("Thunderbreak Regent", "2R", true)]
    public async Task OnlyTheOriginalHasThePaidHasteOnTheStackAndAfterResolving(string name, string? otherMana, bool observesCopies)
    {
        using var game = new TestGame(playersGame: true);
        if (observesCopies)
            game.Game.ObserveCard = (card, zone) => CardObservation.Capture(game.Game, card, zone);
        var source = (Permanent)game.Place(game.Alice, Orb);
        await Tap(game, game.Alice, source);
        if (otherMana is not null) game.AddMana(game.Alice, otherMana);
        var creature = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        bool? hasteAtCast = null;
        game.Services.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (ReferenceEquals(e.Spell.Card, creature))
                hasteAtCast = creature.HasEffectiveKeyword("Haste");
        });
        (await game.CastAsync(game.Alice, creature)).Should().BeTrue();
        var spell = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle().Which;
        spell.ManaSpent.Units.Should().ContainSingle(unit => unit.Source == source.Ref);

        using var checks = new AssertionScope();
        hasteAtCast.Should().BeTrue("the grant exists when the cast is announced");
        creature.HasEffectiveKeyword("Haste").Should().BeTrue("the original is still on the stack");
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Bob);
        var copy = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(item => item.IsCopy).Which;
        copy.ManaSpent.IsEmpty.Should().BeTrue();

        foreach (var viewer in game.Players)
        {
            var originalSnapshot = StateSnapshotter.SnapshotStackObjectCore(spell, viewer).Card!;
            originalSnapshot.Keywords.Should().Contain("Haste");
            originalSnapshot.KeywordDetails.Should().ContainSingle(keyword => keyword.Name == "Haste" && keyword.Added);
            var copySnapshot = StateSnapshotter.SnapshotStackObjectCore(copy, viewer).Card!;
            copySnapshot.Keywords.Should().NotContain("Haste");
            if (name == "Thunderbreak Regent") copySnapshot.Keywords.Should().Contain("Flying");
        }

        await game.ResolveAsync();

        creature.HasEffectiveKeyword("Haste").Should().BeTrue();
        var token = game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().Should().ContainSingle().Which;
        token.IsToken.Should().BeTrue();
        token.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation)]
    public async Task ManaStillWorksAfterItsSourceLeavesButTheGrantEndsWhenTheCreatureBlinks()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Orb);
        var origin = source.Ref;
        await Tap(game, game.Alice, source);
        ScenarioKit.Leave(game, source, ZoneType.Exile);
        var dragon = await CastUsing(game, game.Alice, origin);
        dragon.HasEffectiveKeyword("Haste").Should().BeTrue();

        var old = dragon.Ref;
        await ScenarioKit.Cast(game, game.Alice, "Ephemerate", "W", dragon);
        await game.ResolveAsync();
        dragon.Ref.Should().NotBe(old);
        dragon.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement)]
    public async Task ManaReplacedWithAnotherColorKeepsItsRider()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        await ScenarioKit.Cast(game, game.Alice, "False Dawn", "1W");
        await game.ResolveAsync();
        var source = (Permanent)game.Place(game.Alice, Orb);
        await Tap(game, game.Alice, source, "W");
        var creature = await CastUsing(game, game.Alice, source.Ref);
        creature.HasEffectiveKeyword("Haste").Should().BeTrue();
    }

    [Fact]
    public async Task ACounteredCastsRiderCannotReachALaterIncarnation()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Orb);
        await Tap(game, game.Alice, source);
        var dragon = (Permanent)game.Place(game.Alice, Dragon, ZoneType.Hand);
        (await game.CastAsync(game.Alice, dragon)).Should().BeTrue();
        var spell = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle().Which;
        spell.ManaSpent.Units.Should().ContainSingle().Which.Source.Should().Be(source.Ref);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
        await game.ResolveAsync();
        dragon.Zone.Should().Be(ZoneType.Graveyard);

        game.Services.Zones.MoveCard(dragon, ZoneType.Graveyard, ZoneType.Hand);
        game.AddMana(game.Alice, "C");
        (await game.CastAsync(game.Alice, dragon)).Should().BeTrue();
        await game.ResolveAsync();
        dragon.Zone.Should().Be(ZoneType.Battlefield);
        dragon.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Fact]
    public async Task ACancelledCastLeavesTheFloatedManaAndNoKeywordGrant()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Orb);
        for (var i = 0; i < 3; ++i) game.Place(game.Alice, "Mountain");
        await Tap(game, game.Alice, source);
        var pending = game.Place(game.Alice, "Thunderbreak Regent", ZoneType.Hand);
        var unit = game.Alice.ManaPool.Units.Should().ContainSingle().Which;
        var effects = game.Services.Effects.EffectCount;
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);

        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, pending));
        pending.Zone.Should().Be(ZoneType.Hand);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Services.Effects.EffectCount.Should().Be(effects);
        game.Alice.ManaPool.Units.Should().Equal(unit);

        var dragon = await CastUsing(game, game.Alice, source.Ref);
        dragon.HasEffectiveKeyword("Haste").Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedForksKeepTheExactManaAndTheEffectOnTheResolvingObject(bool stacked)
    {
        using var game = new TestGame(carol: new());
        var player = game.Carol;
        game.SetTurn(player);
        var source = (Permanent)game.Place(player, Orb);
        var creature = (Permanent)game.Place(player, Dragon, ZoneType.Hand);
        await Tap(game, player, source);
        if (stacked) (await game.CastAsync(player, creature)).Should().BeTrue();
        else ScenarioKit.Leave(game, source, ZoneType.Exile);

        var parent = Fork(game.Game);
        var child = Fork(parent.Game);
        foreach (var fork in new[] { child, parent })
        {
            using var scope = fork.Driver.Open();
            fork.State.IsComplete.Should().BeTrue();
            var copy = (Permanent)fork.State.CardMap[creature.InstanceId];
            var caster = copy.Owner!;
            if (!stacked)
            {
                fork.Driver.SetPosition(caster, 1, StepStateType.PreCombatMain);
                caster.ManaPool.Units.Should().ContainSingle().Which.Source.CardId.Should().Be(source.InstanceId);
                (await fork.Driver.ActAsync(caster, new PriorityAction.CastSpell(copy, []))).Should().BeTrue();
            }
            copy.Zone.Should().Be(ZoneType.Stack);
            copy.HasEffectiveKeyword("Haste").Should().BeTrue();
            var spell = fork.Game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle().Which;
            foreach (var viewer in fork.Game.Players)
                StateSnapshotter.SnapshotStackObjectCore(spell, viewer).Card!.Keywords.Should().Contain("Haste");
            await fork.Driver.PriorityRoundAsync();
            copy.Zone.Should().Be(ZoneType.Battlefield);
            copy.HasEffectiveKeyword("Haste").Should().BeTrue();
            creature.Zone.Should().Be(stacked ? ZoneType.Stack : ZoneType.Hand);
        }
        if (!stacked) (await game.CastAsync(player, creature)).Should().BeTrue();
        await game.ResolveAsync();
        creature.HasEffectiveKeyword("Haste").Should().BeTrue();
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(773548), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    [Fact]
    public async Task OrdinaryColorlessPaysForASecondDragonWithoutGrantingHaste()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Orb);
        await Tap(game, game.Alice, source);
        game.AddMana(game.Alice, "C");
        var first = await CastUsing(game, game.Alice, source.Ref);
        var second = (Permanent)game.Place(game.Alice, Dragon, ZoneType.Hand);
        (await game.CastAsync(game.Alice, second)).Should().BeTrue();
        await game.ResolveAsync();

        first.HasEffectiveKeyword("Haste").Should().BeTrue();
        second.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Theory]
    [InlineData("Goblin Piker", "C")]
    [InlineData("Nameless Inversion", "B")]
    public async Task TheManaCanPayForANonDragonCreatureOrANoncreatureDragon(string name, string otherMana)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Orb);
        await Tap(game, game.Alice, source);
        // A kindred spell with changeling is a Dragon without being a creature spell.
        var spell = await ScenarioKit.Cast(game, game.Alice, name, otherMana,
            name == "Nameless Inversion" ? [(object)game.Place(game.Bob, "Hill Giant")] : []);
        var stacked = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle().Which;
        stacked.ManaSpent.Units.Should().Contain(unit => unit.Source == source.Ref);
        CurrentCharacteristics.HasSubtype(spell, CardSubtype.Dragon).Should().Be(name == "Nameless Inversion");
        await game.ResolveAsync();
        if (spell is Permanent permanent && permanent.Zone == ZoneType.Battlefield)
            permanent.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATypeChangeDuringALaterCostDoesNotChangeTheManaSpendMatch(bool dragonAtSpend)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Orb);
        await Tap(game, game.Alice, source);
        var creature = game.Place(game.Alice, new Creature("Creature-type witness", "{1}", 2, 2), ZoneType.Hand);
        creature.SetOffBattlefieldCharacteristics(subtypes: dragonAtSpend ? [CardSubtype.Dragon] : []);
        var flow = new SpellCastFlow(game.Services.Stack, game.Services.Zones, game.Services.EventBus);

        var definition = SpellDefinition.Of() with { AdditionalCosts = [new ChangesSpellSubtype(creature, !dragonAtSpend)] };
        var spell = await flow.CastAsync(game.Alice, creature, definition, game.Script(game.Alice), game.Context(),
            payment: CastPayment.InFlow(PaymentContext.For(game.Alice)));

        spell.ManaSpent.Units.Should().ContainSingle().Which.Source.Should().Be(source.Ref);
        CurrentCharacteristics.HasSubtype(spell.Card, CardSubtype.Dragon).Should().Be(!dragonAtSpend);
        creature.HasEffectiveKeyword("Haste").Should().Be(dragonAtSpend);
        await game.ResolveAsync();
        creature.Zone.Should().Be(ZoneType.Battlefield);
        creature.HasEffectiveKeyword("Haste").Should().Be(dragonAtSpend);
    }

    private sealed class ChangesSpellSubtype(Creature creature, bool dragon) : IAdditionalCost
    {
        public string Description => "Change the subtype of this test spell during payment";
        public bool CanPay(Player caster) => true;
        public bool Pay(Player caster)
        {
            creature.SetOffBattlefieldCharacteristics(subtypes: dragon ? [CardSubtype.Dragon] : []);
            return true;
        }
    }

    [Fact]
    public async Task TheManaCanPayForAnActivatedAbility()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Orb);
        var bat = game.Place(game.Alice, "Blighted Bat");
        await Tap(game, game.Alice, source);
        var ability = bat.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which;
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();
    }

    [Theory]
    [InlineData("{T}: Add {R}.")]
    [InlineData("{T}: Add {R}{R}. If that mana is spent on a Dragon creature spell, it gains haste until end of turn.")]
    [InlineData("{T}: Add {R}. If that mana is spent on a Dragon spell, it gains haste until end of turn.")]
    [InlineData("{T}: Add {R}. If that mana is spent on a Goblin creature spell, it gains haste until end of turn.")]
    [InlineData("{T}: Add {R}. If that mana is spent on a Dragon creature spell, it gains haste.")]
    [InlineData("{T}: Add {R}. When that mana is spent on a Dragon creature spell, it gains haste until end of turn.")]
    public void AdjacentPaymentsAndGrantsDoNotReceiveThisProof(string text)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Orb)!;
        var family = new DragonSpendHasteFamily();
        var reading = family.Read(card, DragonSpendHasteFamily.Printed);
        reading.Should().NotBeNull();
        family.Uncite(family.Cite(reading!), card).Should().Be(reading);
        family.Read(new CardEntity { Name = Orb, TypeLine = "Artifact", OracleText = text }, text).Should().BeNull();
    }

    [Theory]
    [InlineData("Station\n8+ | Flying\n", "")]
    [InlineData("Equipped creature has “Flying\n", "\nTrample.”")]
    public void ADetachedParagraphDoesNotGetTheNormalManaRiderProof(string prefix, string suffix)
    {
        var printed = DragonSpendHasteFamily.Printed;
        var scoped = new CardEntity { Name = Orb, TypeLine = "Artifact", OracleText = prefix + printed + suffix };
        new DragonSpendHasteFamily().Read(scoped, printed).Should().BeNull();
    }

    internal static async Task Tap(TestGame game, Player player, Permanent source, string actualColor = "R")
    {
        var ability = source.Abilities.OfType<ManaAbility>().Should().ContainSingle().Which;
        ability.ManaGenerated.Should().Be(ManaCost.Parse("R"));
        ability.SpendRestriction.Should().BeNull();
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeTrue();
        player.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(actualColor), snow: false));
    }

    private static async Task<Permanent> CastUsing(TestGame game, Player player, ObjectRef origin)
    {
        var card = (Permanent)game.Place(player, Dragon, ZoneType.Hand);
        (await game.CastAsync(player, card)).Should().BeTrue();
        var spell = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle().Which;
        spell.ManaSpent.Units.Should().ContainSingle().Which.Source.Should().Be(origin);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
        return card;
    }
}
