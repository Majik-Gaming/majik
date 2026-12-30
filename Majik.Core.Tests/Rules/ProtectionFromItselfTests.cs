using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

public sealed class ProtectionFromItselfTests : IDisposable
{
    private readonly TestGame _game = new(alice: new(Deck: ["Swamp"]));

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private ContinuousEffectsService Effects => _game.Services.Effects;
    private ReplacementBus Replacements => _game.Services.Replacements;

    public void Dispose() => _game.Dispose();

    // CR 120.7, 702.16b/e, 613.1f, 615.12. The black spell can target the Knight.
    [Theory]
    [InlineData(true, false, false, false, true)]
    [InlineData(false, false, false, false, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, false, true, false, true)]
    [InlineData(true, false, false, true, false)]
    public async Task SelfDamageChecksTheCreaturesOwnProtection(
        bool red, bool losesProtection, bool gainsProtection, bool unpreventable, bool survives)
    {
        var knight = (Creature)_game.Place(Bob, "Silver Knight");
        if (red) Effects.Register(ColorEffects.BecomesColors(knight, [ManaColor.Red]));
        if (gainsProtection) Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(knight));
        var subject = new Affected.Target(0);
        var selfDamage = CardDefinition.Sorcery("Self-damage fixture", "{B}{B}")
            .Spell(targets => targets.Target(TargetSpec.Creature()),
                new EffectDef.DealDamage(subject, new QuantityDef.TargetPower(0), Dealer: subject))
            .Build();
        var shadow = _game.Place(Alice, DefinitionBuild.Build(selfDamage, Alice), ZoneType.Hand);
        _game.AddMana(Alice, "BB");
        var hits = _game.Record<DamageDealtEvent>();

        (await _game.CastAsync(Alice, shadow, knight)).Should().BeTrue();
        if (losesProtection) Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(knight));
        if (gainsProtection)
        {
            var grant = AbilityEffects.Gains(knight, GrantedAbility.Protection("red"));
            Effects.Register(grant);
            grant.Sync();
        }
        if (unpreventable) Replacements.RegisterSuppressor(new DamageCantBePreventedThisTurn());
        await _game.ResolveAsync();

        shadow.Zone.Should().Be(ZoneType.Graveyard);
        knight.Zone.Should().Be(survives ? ZoneType.Battlefield : ZoneType.Graveyard);
        if (survives) knight.Damage.Should().Be(0);
        hits.Should().HaveCount(survives ? 0 : 1);
    }

    // CR 608.2b. Protection gained after announcement makes the target illegal, so even damage that can't be prevented isn't dealt.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GiverOfRunesMakesBallistasAnnouncedSelfTargetIllegal(bool unpreventable)
    {
        var ballista = Ballista();
        if (unpreventable) Replacements.RegisterSuppressor(new DamageCantBePreventedThisTurn());
        var giver = _game.Place(Alice, "Giver of Runes");
        (await _game.ActivateAsync(Alice, Activation(ballista), ballista)).Should().BeTrue();
        _game.Script(Alice).QueueChoice(options => [options.Single(o => o.ToString() == "Colorless")]);
        (await _game.ActivateAsync(Alice, Activation(giver), ballista)).Should().BeTrue();
        await _game.ResolveAsync();

        ballista.Damage.Should().Be(0);
        ballista.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    // CR 702.16b/j. A damage suppressor does not change targeting.
    [Theory]
    [InlineData("everything", true, false)]
    [InlineData("creatures", true, false)]
    [InlineData("artifacts", true, false)]
    [InlineData("colorless", true, true)]
    [InlineData("blue", false, false)]
    public async Task BallistaCanTargetItselfOnlyIfItLacksTheQuality(
        string quality, bool protectedFromItself, bool unpreventable)
    {
        var ballista = Ballista();
        ballista.AddAbility(new ProtectionAbility(quality));
        if (unpreventable) Replacements.RegisterSuppressor(new DamageCantBePreventedThisTurn());
        var ability = Activation(ballista);
        var candidates = TargetEvaluator.Candidates(ability.TargetRequests.Single().Spec, _game.Context(),
            new TargetChooser(Alice, ballista));

        candidates.Should().Contain(Bob);
        candidates.Contains(ballista).Should().Be(!protectedFromItself);
        (await _game.ActivateAsync(Alice, ability, ballista)).Should().Be(!protectedFromItself);
        await _game.ResolveAsync();

        ballista.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(protectedFromItself ? 3 : 2);
        ballista.Damage.Should().Be(protectedFromItself ? 0 : 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(64)]
    public void ListingTargetCandidatesChecksTheSourcesOwnProtectionOnce(int creatures)
    {
        // Triskelion: a data definition's described pool ("any target") asks targetability a second time.
        var ballista = (Creature)_game.Place(Alice, "Triskelion");
        ballista.Counters.Add(CounterType.PlusOnePlusOne, 3);
        var selfChecks = 0;
        ballista.AddAbility(new ProtectionAbility("colorless", null, () =>
        {
            selfChecks++;
            return true;
        }));
        for (var i = 1; i < creatures; i++) _game.Place(Bob, "Grizzly Bears");

        var candidates = TargetEvaluator.Candidates(Activation(ballista).TargetRequests.Single().Spec,
            _game.Context(), new TargetChooser(Alice, ballista));

        candidates.OfType<Creature>().Should().HaveCount(creatures - 1);
        selfChecks.Should().Be(1);
    }

    [Fact]
    public async Task SpiritMantleStopsBallistaTargetingItselfUntilTheAuraLeaves()
    {
        var ballista = Ballista();
        var mantle = _game.Place(Alice, "Spirit Mantle", ZoneType.Hand);
        _game.AddMana(Alice, "WW");
        (await _game.CastAsync(Alice, mantle, ballista)).Should().BeTrue();
        await _game.ResolveAsync();
        ((Permanent)mantle).AttachedTo.Should().BeSameAs(ballista);

        (await _game.ActivateAsync(Alice, Activation(ballista), ballista)).Should().BeFalse();
        _game.Script(Alice).DiscardQueuedAnswers();
        ballista.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);

        _game.Leave(mantle, ZoneType.Graveyard);
        (await _game.ActivateAsync(Alice, Activation(ballista), ballista)).Should().BeTrue();
        await _game.ResolveAsync();
        ballista.Damage.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UntargetedDamageReachesOtherCreaturesThroughEitherFunnel(bool awaited)
    {
        var source = RedCreature();
        var bears = (Creature)_game.Place(Bob, "Grizzly Bears");
        var context = new ResolutionContext(Alice, null, _game.Context(), []);
        using (DamageFunnel.Simultaneously())
        {
            foreach (var target in new[] { source, bears })
            {
                if (awaited) await DamageFunnel.DealWithResultAsync(target, 1, context, source);
                else DamageFunnel.Deal(target, 1, source, bus: Replacements);
            }
        }

        source.Damage.Should().Be(0);
        bears.Damage.Should().Be(1);
    }

    // CR 614.9, 616.1. Redirection changes the recipient and preserves the source.
    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 1, 1)]
    public void RedirectionRechecksProtectionAndCanCompeteWithIt(bool startsOnSelf, int choice, int bearsDamage)
    {
        var source = RedCreature();
        var bears = (Creature)_game.Place(Bob, "Grizzly Bears");
        Permanent initial = startsOnSelf ? source : bears;
        Permanent destination = startsOnSelf ? bears : source;
        Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.Target, initial),
            (intent, _) => intent with { TargetCreature = destination }));
        var asked = CaptureReplacementChoice(choice);

        DamageFunnel.Deal(initial, 1, source, bus: Replacements);

        asked.Should().HaveCount(startsOnSelf ? 1 : 0);
        source.Damage.Should().Be(0);
        bears.Damage.Should().Be(bearsDamage);
    }

    // CR 616.1, 615.6. Only the selected effect applies to the event.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void TheOneShotShieldIsUsedOnlyWhenChosen(int choice, bool shieldRemains)
    {
        var source = RedCreature();
        var shield = new OneShotShield(source);
        Replacements.Register(shield);
        var asked = CaptureReplacementChoice(choice);

        DamageFunnel.Deal(source, 1, source, bus: Replacements).Should().Be(0);

        asked.Should().ContainSingle();
        Replacements.Registered<DamageIntent>().Contains(shield).Should().Be(shieldRemains);
        source.Damage.Should().Be(0);
    }

    [Theory]
    [InlineData("Infect")]
    [InlineData("Wither")]
    public void PreventedDamageDoesNotProduceDamageConsequences(string keyword)
    {
        var source = RedCreature();
        foreach (var name in new[] { "Lifelink", "Deathtouch", keyword })
            source.AddAbility(new KeywordAbility(name, source, Alice));
        var hits = _game.Record<DamageDealtEvent>();

        DamageFunnel.Deal(source, 2, source, bus: Replacements, events: _game.Services.EventBus);
        _game.CheckStateBasedActions();

        hits.Should().BeEmpty();
        Alice.LifeTotal.Should().Be(20);
        source.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.MarkedForDestructionByDeathtouch.Should().BeFalse();
    }

    [Fact]
    public void ACreatureFightingItselfPreventsItsDamage()
    {
        var source = RedCreature();
        using (_game.Game.EnterScope()) Fx.Fight(source, source);
        _game.CheckStateBasedActions();

        source.Zone.Should().Be(ZoneType.Battlefield);
        source.Damage.Should().Be(0);
    }

    // CR 303.4d, 301.5c, 704.5m/n. Inject an illegal attachment for the SBA.
    [Theory]
    [InlineData("Spirit Mantle", false, ZoneType.Graveyard)]
    [InlineData("Spirit Mantle", true, ZoneType.Graveyard)]
    [InlineData("Bonesplitter", false, ZoneType.Battlefield)]
    [InlineData("Bonesplitter", true, ZoneType.Battlefield)]
    public void AnAttachmentCannotStayAttachedToItself(string name, bool protection, ZoneType finalZone)
    {
        var attachment = (Permanent)_game.Place(Alice, name);
        Effects.Register(TypeEffects.Animation(attachment, []));
        Effects.Register(PtEffects.AnimatedBasePt(attachment, 2, 2));
        if (protection) attachment.AddAbility(new ProtectionAbility("everything"));
        attachment.LiveState.Host = TrackedObject.Of(attachment);
        attachment.Enchanted.Should().BeSameAs(attachment);

        _game.CheckStateBasedActions();

        attachment.Enchanted.Should().BeNull();
        attachment.Zone.Should().Be(finalZone);
    }

    [Fact]
    public async Task AWhiteAuraFallsOffWhenItsBearerGainsProtectionFromWhite()
    {
        var bears = (Permanent)_game.Place(Alice, "Grizzly Bears");
        var giver = _game.Place(Alice, "Giver of Runes");
        var aura = (Permanent)_game.Place(Alice, "Pacifism", ZoneType.Hand);
        _game.AddMana(Alice, "WW");
        (await _game.CastAsync(Alice, aura, bears)).Should().BeTrue();
        await _game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(bears);

        _game.Script(Alice).QueueChoice(options => [options.Single(o => o.ToString() == "White")]);
        (await _game.ActivateAsync(Alice, Activation(giver), bears)).Should().BeTrue();
        await _game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public void ATokenCopyOfYawgmothCannotTargetItselfOrTheOriginal()
    {
        var original = (Permanent)_game.Place(Bob, "Yawgmoth, Thran Physician");
        var token = (Permanent)_game.Place(Alice, "Grizzly Bears");
        token.MarkAsToken();
        CopyEffects.RegisterCopy(Effects, token, original);
        var fodder = _game.Place(Alice, "Savannah Lions");

        var candidates = TargetEvaluator.Candidates(Activation(token).TargetRequests.Single().Spec,
            _game.Context(), new TargetChooser(Alice, token));

        candidates.Should().Contain(fodder).And.NotContain(token).And.NotContain(original);
    }

    [Fact]
    public async Task AYawgmothWhoBecomesOnlyAZombieCanTargetHimself()
    {
        var yawgmoth = (Permanent)_game.Place(Alice, "Yawgmoth, Thran Physician");
        var fodder = _game.Place(Alice, "Savannah Lions");
        Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(yawgmoth));
        Effects.Register(TypeEffects.AddSubtype(yawgmoth, CardSubtype.Zombie));
        yawgmoth.GetEffectiveSubtypes().Should().BeEquivalentTo([CardSubtype.Zombie]);
        _game.Script(Alice).QueueFromBattlefield(fodder);

        (await _game.ActivateAsync(Alice, Activation(yawgmoth), yawgmoth)).Should().BeTrue();
        await _game.ResolveAsync();

        yawgmoth.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(1);
        fodder.Zone.Should().Be(ZoneType.Graveyard);
    }

    private Creature Ballista()
    {
        var ballista = (Creature)_game.Place(Alice, "Walking Ballista");
        ballista.Counters.Add(CounterType.PlusOnePlusOne, 3);
        return ballista;
    }

    private Creature RedCreature()
    {
        var creature = _game.Place(Alice, new Creature("Red creature", "{2}{R}", 3, 4));
        creature.AddAbility(new ProtectionAbility("red"));
        return creature;
    }

    private static ActivatedAbility Activation(ICard card) =>
        card.Abilities.OfType<ActivatedAbility>().First(a => a.TargetRequests.Count > 0);

    private List<Player> CaptureReplacementChoice(int choice)
    {
        var asked = new List<Player>();
        Replacements.OrderChooser = (player, orders) =>
        {
            player.Should().BeSameAs(Alice);
            orders.Should().HaveCount(2);
            asked.Add(player);
            return choice;
        };
        return asked;
    }

    private sealed class OneShotShield(Permanent bearer) : IDamagePrevention
    {
        public bool OneShot => true;
        public object Tag => this;
        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) => ReferenceEquals(intent.Target, bearer);
        public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history) => null;
        public string Instead(DamageIntent intent) => "Uses up the shield";
    }
}
