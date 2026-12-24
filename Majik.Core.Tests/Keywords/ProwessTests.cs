using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Spells;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;
using Creature = Majik.Core.Cards.Creature;
using Majik.TestSupport;

[Trait("Category", "Guard")]
public class ProwessTests : IDisposable
{
    private readonly TestGame _game = new();
    private Majik.Core.Events.IEventBus _bus => _game.Services.EventBus;
    private ContinuousEffectsService _effects => _game.Services.Effects;
    private Player _alice => _game.Alice;

    public void Dispose() => _game.Dispose();

    [Theory]
    [InlineData("printed")]
    [InlineData("definition")]
    [InlineData("registry")]
    [InlineData("Thor Odinson")]
    public async Task EachInstanceResolvesSeparately(string construction)
    {
        var bearer = construction switch
        {
            "definition" => (Creature)DefinitionBuild.Build(CardDefinition.Creature("Double prowess", "R", 2, 2)
                .WithKeyword("Prowess").WithKeyword("Prowess"), _alice),
            "registry" => FromRegistry(),
            "Thor Odinson" => (Creature)_game.Game.CreateCard(_alice, construction),
            _ => Jessica(),
        };
        _game.Place(_alice, bearer);
        var original = (bearer.Power, bearer.Toughness);
        var first = _game.Place(_alice, "Mishra's Bauble", ZoneType.Hand);
        var second = _game.Place(_alice, "Mishra's Bauble", ZoneType.Hand);
        _game.SetTurn(_alice);

        (await _game.CastAsync(_alice, first)).Should().BeTrue();
        QueueProwess().Should().Be(2);
        (bearer.Power, bearer.Toughness).Should().Be(original);
        await ResolveTop();
        (bearer.Power, bearer.Toughness).Should().Be((original.Power + 1, original.Toughness + 1));
        _game.Services.Stack.GetAll().OfType<TriggeredAbility>().Should().ContainSingle();
        await _game.ResolveAsync();
        (bearer.Power, bearer.Toughness).Should().Be((original.Power + 2, original.Toughness + 2));
        (await _game.CastAsync(_alice, second)).Should().BeTrue();
        await _game.ResolveAsync();
        (bearer.Power, bearer.Toughness).Should().Be((original.Power + 4, original.Toughness + 4));
    }

    [Fact]
    public async Task ATriggerDoesNotPumpTheCreatureReturnedByCloudshift()
    {
        var bearer = (Creature)_game.Place(_alice, "Monastery Swiftspear");
        var bolt = _game.Place(_alice, "Lightning Bolt", ZoneType.Hand);
        var blink = _game.Place(_alice, "Cloudshift", ZoneType.Hand);
        var bauble = _game.Place(_alice, "Mishra's Bauble", ZoneType.Hand);
        var before = bearer.Ref;
        _game.SetTurn(_alice);
        _game.AddMana(_alice, "RW");

        (await _game.CastAsync(_alice, bolt, _game.Bob)).Should().BeTrue();
        QueueProwess().Should().Be(1);
        (await _game.CastAsync(_alice, blink, bearer)).Should().BeTrue();
        QueueProwess().Should().Be(2);
        await ResolveTop();
        (bearer.Power, bearer.Toughness).Should().Be((2, 3));
        await ResolveTop();
        bearer.Zone.Should().Be(ZoneType.Battlefield);
        bearer.Ref.Should().NotBe(before);
        (bearer.Power, bearer.Toughness).Should().Be((1, 2));

        await _game.ResolveAsync();
        (bearer.Power, bearer.Toughness).Should().Be((1, 2));
        (await _game.CastAsync(_alice, bauble)).Should().BeTrue();
        QueueProwess().Should().Be(1);
        await _game.ResolveAsync();
        (bearer.Power, bearer.Toughness).Should().Be((2, 3));
    }

    [Fact]
    public async Task CounteringOneProwessLeavesTheOther()
    {
        var bearer = _game.Place(_alice, Jessica());
        var bauble = _game.Place(_alice, "Mishra's Bauble", ZoneType.Hand);
        var counter = _game.Place(_game.Bob, "Tale's End", ZoneType.Hand);
        _game.SetTurn(_alice);
        _game.AddMana(_game.Bob, "1U");
        (await _game.CastAsync(_alice, bauble)).Should().BeTrue();
        QueueProwess().Should().Be(2);

        var top = _game.Services.Stack.TargetableEntries().Last();
        (await _game.CastAsync(_game.Bob, counter, top)).Should().BeTrue();
        await _game.ResolveAsync();

        counter.Zone.Should().Be(ZoneType.Graveyard);
        bauble.Zone.Should().Be(ZoneType.Battlefield);
        (bearer.Power, bearer.Toughness).Should().Be((3, 3));
    }

    [Fact]
    public async Task ATriggerResolvesWithoutRegisteringAPumpWhenItsSourceIsGone()
    {
        var bearer = (Creature)_game.Place(_alice, "Monastery Swiftspear");
        var bauble = _game.Place(_alice, "Mishra's Bauble", ZoneType.Hand);
        var bolt = _game.Place(_game.Bob, "Lightning Bolt", ZoneType.Hand);
        _game.SetTurn(_alice);
        _game.AddMana(_game.Bob, "R");
        var effects = _effects.EffectCount;
        (await _game.CastAsync(_alice, bauble)).Should().BeTrue();
        QueueProwess().Should().Be(1);

        (await _game.CastAsync(_game.Bob, bolt, bearer)).Should().BeTrue();
        await _game.ResolveAsync();

        bearer.Zone.Should().Be(ZoneType.Graveyard);
        (bearer.Power, bearer.Toughness).Should().Be((1, 2));
        _game.Services.Stack.GetAll().Should().BeEmpty();
        _effects.EffectCount.Should().Be(effects);
    }

    [Fact]
    public async Task ATriggerStillPumpsAfterItsSourceLosesProwess()
    {
        var bearer = (Creature)_game.Place(_alice, "Monastery Swiftspear");
        var first = _game.Place(_alice, "Mishra's Bauble", ZoneType.Hand);
        var next = _game.Place(_alice, "Mishra's Bauble", ZoneType.Hand);
        var dressDown = _game.Place(_game.Bob, "Dress Down", ZoneType.Hand);
        _game.Place(_game.Bob, "Island", ZoneType.Library);
        _game.SetTurn(_alice);
        _game.AddMana(_game.Bob, "1U");
        (await _game.CastAsync(_alice, first)).Should().BeTrue();
        QueueProwess().Should().Be(1);
        (await _game.CastAsync(_game.Bob, dressDown)).Should().BeTrue();
        await _game.ResolveAsync();

        bearer.Abilities.OfType<TriggeredAbility>().Should().BeEmpty();
        (bearer.Power, bearer.Toughness).Should().Be((2, 3));
        (await _game.CastAsync(_alice, next)).Should().BeTrue();
        QueueProwess().Should().Be(0);
        await _game.ResolveAsync();
        (bearer.Power, bearer.Toughness).Should().Be((2, 3));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(10, 1)]
    [InlineData(10, 2)]
    [InlineData(100, 1)]
    [InlineData(100, 2)]
    public async Task OnlyMatchingCastsFireAndResolveOncePerTokenInstance(int bearers, int instances)
    {
        var spec = new TokenFactory.TokenSpec(2, 2,
            Keywords: Enumerable.Repeat("Prowess", instances).ToArray(), Named: "Prowess token");
        var tokens = TokenFactory.CreateOnBattlefield(spec, _alice, bearers, _game.Services.Zones, _alice.Replacements);
        var memnite = _game.Place(_alice, "Memnite", ZoneType.Hand);
        var bauble = _game.Place(_alice, "Mishra's Bauble", ZoneType.Hand);
        _game.SetTurn(_alice);
        (await _game.CastAsync(_alice, memnite)).Should().BeTrue();
        QueueProwess().Should().Be(0);
        await _game.ResolveAsync();

        var before = _effects.EffectCount;
        (await _game.CastAsync(_alice, bauble)).Should().BeTrue();
        QueueProwess().Should().Be(bearers * instances);
        await _game.ResolveAsync();
        tokens.Should().OnlyContain(t => t.Power == 2 + instances && t.Toughness == 2 + instances);
        _effects.EffectCount.Should().Be(before + bearers * instances);
    }

    [Theory]
    [InlineData("printed")]
    [InlineData("definition")]
    [InlineData("grant")]
    public async Task ACopyKeepsIntrinsicInstancesAndStartsAtPrintedStats(string construction)
    {
        var bearer = construction switch
        {
            "printed" => _game.Place(_alice, Jessica()),
            "definition" => _game.Place(_alice, (Creature)DefinitionBuild.Build(
                CardDefinition.Creature("Double prowess", "R", 2, 2)
                    .WithKeyword("Prowess").WithKeyword("Prowess"), _alice)),
            _ => (Creature)_game.Place(_alice, "Monastery Swiftspear"),
        };
        var original = (bearer.Power, bearer.Toughness);
        var first = _game.Place(_alice, "Mishra's Bauble", ZoneType.Hand);
        var second = _game.Place(_alice, "Mishra's Bauble", ZoneType.Hand);
        _game.SetTurn(_alice);
        if (construction == "grant")
        {
            using var scope = _game.Game.EnterScope();
            _effects.Register(AbilityEffects.Gains(bearer, GrantedAbility.Keyword("Prowess")));
            _effects.SyncAbilityGrants();
        }
        bearer.Abilities.OfType<TriggeredAbility>().Where(t => t.KeywordName == "Prowess")
            .Should().HaveCount(2).And.OnlyContain(t => ProwessFactory.PumpsOn(t, _effects));

        (await _game.CastAsync(_alice, first)).Should().BeTrue();
        QueueProwess().Should().Be(2);
        await _game.ResolveAsync();
        (bearer.Power, bearer.Toughness).Should().Be((original.Power + 2, original.Toughness + 2));

        Creature copy;
        using (_game.Game.EnterScope())
            copy = (Creature)TokenFactory.CreateCopies(bearer, _alice).Single();
        (copy.Power, copy.Toughness).Should().Be(original);
        var copiedInstances = construction == "grant" ? 1 : 2;
        copy.Abilities.OfType<TriggeredAbility>().Where(t => t.KeywordName == "Prowess")
            .Should().HaveCount(copiedInstances).And.OnlyContain(t => ProwessFactory.PumpsOn(t, _effects));
        (await _game.CastAsync(_alice, second)).Should().BeTrue();
        QueueProwess().Should().Be(2 + copiedInstances);
        await _game.ResolveAsync();
        (copy.Power, copy.Toughness).Should().Be((original.Power + copiedInstances, original.Toughness + copiedInstances));
        (bearer.Power, bearer.Toughness).Should().Be((original.Power + 4, original.Toughness + 4));
    }

    [Fact]
    public async Task ATokenCopyCreditsItsSuppliedProwessAndBuildsTheMissingInstance()
    {
        var spec = new TokenFactory.TokenSpec(2, 2,
            Keywords: ["Prowess", "Prowess"],
            Abilities: (token, player) => [KeywordTriggers.Build("Prowess", token, player)], Named: "Double prowess token");
        var bearer = TokenFactory.CreateOnBattlefield(spec, _alice, _game.Services.Zones);
        Creature copy;
        using (_game.Game.EnterScope())
            copy = (Creature)TokenFactory.CreateCopies(bearer, _alice).Single();
        var bauble = _game.Place(_alice, "Mishra's Bauble", ZoneType.Hand);
        _game.SetTurn(_alice);

        (await _game.CastAsync(_alice, bauble)).Should().BeTrue();
        QueueProwess().Should().Be(4);
        await _game.ResolveAsync();

        (bearer.Power, bearer.Toughness).Should().Be((4, 4));
        (copy.Power, copy.Toughness).Should().Be((4, 4));
    }

    // CR 109.5, 603.3a, 611.2c. Only the current controller's casts trigger. A firing keeps the
    // controller it had when it triggered and still pumps the same permanent after control moves.
    [Fact]
    public async Task OnlyTheCurrentControllersCastsTriggerAndAPendingFiringSurvivesAControlChange()
    {
        using var game = new TestGame(carol: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        var bearer = (Creature)game.Place(alice, "Monastery Swiftspear");
        var alicesBolt = game.Place(alice, "Lightning Bolt", ZoneType.Hand);
        var bauble = game.Place(carol, "Mishra's Bauble", ZoneType.Hand);
        var bobsBolt = game.Place(bob, "Lightning Bolt", ZoneType.Hand);
        game.SetTurn(carol);
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(bearer, carol));
        bearer.Controller.Should().BeSameAs(carol);
        game.AddMana(alice, "R");
        game.AddMana(bob, "R");

        (await game.CastAsync(alice, alicesBolt, bob)).Should().BeTrue();
        Queue(game, carol).Should().BeEmpty("the owner does not control it");
        await game.ResolveAsync();
        (bearer.Power, bearer.Toughness).Should().Be((1, 2));

        (await game.CastAsync(carol, bauble)).Should().BeTrue();
        var firing = Queue(game, carol).Should().ContainSingle().Which;
        firing.Controller.Should().BeSameAs(carol);
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(bearer, bob));
        bearer.Controller.Should().BeSameAs(bob);
        firing.Controller.Should().BeSameAs(carol);
        await game.ResolveAsync();
        (bearer.Power, bearer.Toughness).Should().Be((2, 3));

        (await game.CastAsync(bob, bobsBolt, alice)).Should().BeTrue();
        Queue(game, carol).Should().ContainSingle().Which.Controller.Should().BeSameAs(bob);
        await game.ResolveAsync();
        (bearer.Power, bearer.Toughness).Should().Be((3, 4));
    }

    // CR 707.10. A copy of a spell put on the stack is not cast: only Reverberate itself triggers.
    [Fact]
    public async Task ACopiedSpellThatIsNotCastDoesNotTrigger()
    {
        var bearer = (Creature)_game.Place(_alice, "Monastery Swiftspear");
        var bolt = _game.Place(_alice, "Lightning Bolt", ZoneType.Hand);
        var reverberate = _game.Place(_alice, "Reverberate", ZoneType.Hand);
        _game.SetTurn(_alice);
        _game.AddMana(_alice, "RRR");

        (await _game.CastAsync(_alice, bolt, _game.Bob)).Should().BeTrue();
        QueueProwess().Should().Be(1);
        var boltSpell = _game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single(s => ReferenceEquals(s.Card, bolt));
        (await _game.CastAsync(_alice, reverberate, boltSpell)).Should().BeTrue();
        _game.Script(_alice).QueueTargets([_game.Bob]);
        QueueProwess().Should().Be(2);
        await _game.ResolveAsync();

        _game.Bob.LifeTotal.Should().Be(14, "the original and its copy each dealt 3");
        (bearer.Power, bearer.Toughness).Should().Be((3, 4));
    }

    private static TriggeredAbility[] Queue(TestGame game, Player active)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Triggers.PutPendingTriggersOnStack(active);
        return game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(t => t.KeywordName == "Prowess").ToArray();
    }

    private Creature Jessica()
    {
        var row = new EmbeddedCardRepository().GetByName("Reverend Mother Jessica")!;
        var bearer = new Creature(row.Name, "R", 2, 2);
        KeywordBinder.Bind(bearer, row, _alice, _effects);
        KeywordBinder.Bind(bearer, row, _alice, _effects);
        return bearer;
    }

    private Creature FromRegistry()
    {
        var bearer = new Creature("Double prowess", "R", 2, 2);
        var create = KeywordRegistry.GetKeywordInfo("prowess")!.CreateAbility!;
        for (var i = 0; i < 2; i++)
            bearer.AddAbility((TriggeredAbility)create(bearer, _alice)!);
        return bearer;
    }

    private int QueueProwess()
    {
        using var scope = _game.Game.EnterScope();
        _game.Services.Triggers.PutPendingTriggersOnStack(_alice);
        return _game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(t => t.KeywordName == "Prowess");
    }

    private async Task ResolveTop()
    {
        using var scope = _game.Game.EnterScope();
        await _game.Services.Resolver.ResolveTopAsync(_game.Services.Stack, _game.Script, _game.Context());
    }

    [Fact]
    public void NoncreatureSpellCast_BoostsProwess_UntilEndOfTurn()
    {
        var stack = _game.Services.Stack;
        var triggers = _game.Services.Triggers;

        var monk = _game.Place(_alice, new Creature("Monastery Swiftspear", "R", 1, 2)
        {
            Owner = _alice, Controller = _alice, 
            ActiveEffects = _effects,
        });
        var prowess = ProwessFactory.Build(monk, _effects);
        monk.AddAbility(prowess);
        triggers.BindCard(monk);

        // Alice casts an instant.
        var bolt = new Instant("Lightning Bolt", "R") { Owner = _alice };
        var spell = new Majik.Core.Spells.Spell(bolt, _alice);
        _bus.Publish(new SpellCastEvent(spell));

        triggers.PendingCount.Should().Be(1);
        triggers.PutPendingTriggersOnStack(_alice);
        var trig = stack.Pop()!;
        trig.Resolve();

        monk.Power.Should().Be(2);

        // After end-of-turn cleanup, prowess fades.
        _effects.ExpireEndOfTurn();
        monk.Power.Should().Be(1);
    }

    [Fact]
    public void CreatureSpellCast_DoesNotTriggerProwess()
    {
        var stack = _game.Services.Stack;
        var triggers = _game.Services.Triggers;

        var monk = _game.Place(_alice, new Creature("Monastery Swiftspear", "R", 1, 2)
        {
            Owner = _alice, Controller = _alice, 
            ActiveEffects = _effects,
        });
        var prowess = ProwessFactory.Build(monk, _effects);
        monk.AddAbility(prowess);
        triggers.BindCard(monk);

        var bears = new Creature("Bears", "1G", 2, 2) { Owner = _alice };
        var spell = new Majik.Core.Spells.Spell(bears, _alice);
        _bus.Publish(new SpellCastEvent(spell));

        triggers.PendingCount.Should().Be(0);
        monk.Power.Should().Be(1);
    }
}
