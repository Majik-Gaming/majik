using FluentAssertions;
using Majik.Bot;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Project items 356242021 and 356386068: the one judge of a cast, at priority and for what is cast as something
/// resolves, for both bots, in real games.</summary>
[Trait("Category", "Guard")]
public sealed class BotCastJudgeTests
{
    public static TheoryData<bool, int> Bots => new() { { true, 2 }, { true, 4 }, { false, 2 }, { false, 4 } };

    private static IPlayerAgent BotFor(Player player, bool clientBot) => clientBot
        ? new BotPlayerAgent(player, new BotConfig("Default"))
        : new HeuristicBotAgent();

    private static TestGame Seated(bool clientBot, int seats, int life = 20, int opponentLife = 20)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 10)], Life: life);
        var other = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 10)], Life: opponentLife);
        var game = new TestGame(alice: deck, bob: other, carol: seats > 2 ? other : null, dave: seats > 3 ? other : null);
        foreach (var player in game.Players)
            game.SetAgent(player, BotFor(player, clientBot));
        game.SetTurn(game.Alice);
        return game;
    }

    private static Card[] Lands(TestGame game, string name, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => game.Place(game.Alice, name, ZoneType.Battlefield))];

    private static async Task CastExpertiseAsync(TestGame game)
    {
        var spell = game.Place(game.Alice, "Rishkar's Expertise", ZoneType.Hand);
        game.AddMana(game.Alice, "4GG");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
    }

    // ── at priority ──────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnAuraThatHoldsItsHostTargetsTheStrongestOpposingAttacker(bool clientBot, int seats)
    {
        // Isolate the static line. The tap on entry has no part in this targeting decision.
        var definition = CardDefinition.Enchantment("Claustrophobia", "{1}{U}{U}").WithSubtype(CardSubtype.Aura)
            .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
            .WithAbility(RuleEffects.StaticDoesNotUntap(Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature))))
            .Build();
        foreach (var (hasEnemy, tapped) in new[] { (true, true), (true, false), (false, false) })
        {
            using var game = Seated(clientBot, seats);
            game.Place(game.Alice, "Craw Wurm");
            Permanent? attacker = null;
            if (hasEnemy)
            {
                game.Place(game.Bob, tapped ? "Hill Giant" : "Grizzly Bears");
                attacker = (Permanent)game.Place(game.Players[^1], "Hill Giant");
                if (tapped) attacker.Tap();
            }
            // #4895 refuses even a test cast until the entire Aura is proved. Check the
            // decision on the defined card and play the same rule on a complete Aura.
            var fixture = DefinitionBuild.Build(definition, game.Alice);
            var context = game.Context(game.Alice);
            var target = Assert.Single(context.SpellDefinitions!(fixture, game.Alice)!.TargetRequests);
            Assert.Equal(TargetPolarity.Harmful, TargetEffect.OfSpell(fixture, target, 0, 1).Polarity);
            Assert.Equal(hasEnemy, CastJudge.WouldCast(context, fixture));
            if (hasEnemy)
            {
                var creatures = game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).Cast<object>().ToArray();
                context.Stack.BeginCast(fixture, game.Alice, fixture.InstanceId);
                var choice = await BotFor(game.Alice, clientBot).ChooseTargetsAsync(context, target.WithCandidates(creatures));
                context.Stack.EndCast(fixture);
                Assert.Same(attacker, Assert.Single(choice));
            }

            Lands(game, "Island", 4);
            var aura = (Permanent)game.Place(game.Alice, "Dehydration", ZoneType.Hand);
            await game.ResolveAsync();
            Assert.Equal(hasEnemy ? ZoneType.Battlefield : ZoneType.Hand, aura.Zone);
            Assert.Same(attacker, aura.AttachedTo);
        }
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnUntapBanIgnoresADefenderAndCanLockAManaLand(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var foe = game.Players[^1];
        var wall = (Permanent)game.Place(foe, "Wall of Omens");
        wall.Tap();
        Lands(game, "Island", 4);
        var dehydration = game.Place(game.Alice, "Dehydration", ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, dehydration.Zone);

        var land = (Permanent)game.Place(foe, "Seat of the Synod");
        var fixture = DefinitionBuild.Build(CardDefinition.Enchantment("Land Aura fixture", "{U}").WithSubtype(CardSubtype.Aura)
            .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(EnchantCreatureFamily.Host.Land))
            .WithAbility(RuleEffects.StaticDoesNotUntap(Selector.AttachedToMatching(ObjectFilter.Is(CardType.Land))))
            .Build(), game.Alice);
        Assert.True(CastJudge.WouldCast(game.Context(game.Alice), fixture));

        var encrust = (Permanent)game.Place(game.Alice, "Encrust", ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Same(land, encrust.AttachedTo);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task DeadlockTrapSpendsEnergyOnlyOnRelevantCombatAcrossTenTurns(bool clientBot, int seats)
    {
        foreach (var (hasCombatTarget, attacking) in new[] { (true, false), (true, true), (false, false) })
        {
            using var game = Seated(clientBot, seats, life: 60, opponentLife: 60);
            foreach (var opponent in game.Players.Skip(1))
            {
                game.SetAgent(opponent, game.Script(opponent));
                if (hasCombatTarget) game.Place(opponent, attacking ? "Wall of Omens" : "Hill Giant");
                var tapped = (Permanent)game.Place(opponent, "Craw Wurm");
                tapped.Tap();
                game.Services.Effects.Register(RuleEffects.PermanentBan(tapped, new RuleChange.CantUntapDuringStep(),
                    DurationDef.Indefinite, opponent));
            }
            if (attacking) game.Place(game.Alice, "Colossal Dreadmaw");
            var trap = (Permanent)game.Enter(game.Alice, "Deadlock Trap");
            await game.ResolveAsync();
            Assert.Equal(2, game.Alice.EnergyCounters);

            var used = new List<(Player Active, StepStateType? Step, IActivatedAbility Ability)>();
            game.Services.EventBus.Subscribe<AbilityActivatedEvent>(activation =>
            {
                if (activation.Ability.Source != trap) return;
                var context = game.Context(game.Alice);
                used.Add((context.ActivePlayer, context.CurrentPhase, activation.Ability));
            });
            Assert.Equal(10, (await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 10)).TurnsPlayed);

            Assert.Equal(2 - used.Count, game.Alice.EnergyCounters);
            if (hasCombatTarget) Assert.NotEmpty(used);
            else Assert.Empty(used);
            Assert.All(used, activation =>
            {
                var ability = Assert.IsAssignableFrom<ActivatedAbility>(activation.Ability);
                var target = Assert.IsAssignableFrom<Permanent>(Assert.Single(ability.ChosenTargets.SelectMany(slot => slot)));
                Assert.NotSame(game.Alice, target.Controller);
                Assert.Equal(attacking ? "Wall of Omens" : "Hill Giant", target.Name);
                Assert.Equal(attacking ? StepStateType.DeclareAttackers : StepStateType.BeginningOfCombat, activation.Step);
                Assert.Same(attacking ? game.Alice : target.Controller, activation.Active);
            });
        }
    }

    // The deck-built Auras that tap what they enter on: cast on an opposing creature, never on the bot's own.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnAuraThatTapsItsHostIsCastOnAnOpposingCreature(bool clientBot, int seats)
    {
        foreach (var name in new[] { "Claustrophobia", "Fall from Favor" })
        foreach (var hasEnemy in new[] { true, false })
        {
            using var game = Seated(clientBot, seats);
            game.Place(game.Alice, "Craw Wurm");
            var enemy = hasEnemy ? (Permanent)game.Place(game.Players[^1], "Hill Giant") : null;
            Lands(game, "Island", 3);
            var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);

            await game.ResolveAsync();

            Assert.Equal(hasEnemy ? ZoneType.Battlefield : ZoneType.Hand, aura.Zone);
            Assert.Same(enemy, aura.AttachedTo);
            if (enemy is not null) Assert.True(enemy.IsTapped);
        }
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ControllerRestrictedHelpAndUnrestrictedHarmGoOnTheRightSides(bool clientBot, int seats)
    {
        foreach (var (name, land, helps) in new[]
        {
            ("Cartouche of Knowledge", "Island", true),
            ("Mire's Grasp", "Swamp", false),
        })
        foreach (var hasRightHost in new[] { false, true })
        {
            using var game = Seated(clientBot, seats);
            var right = helps ? game.Alice : game.Players[^1];
            var wrong = helps ? game.Players[^1] : game.Alice;
            var bystander = (Permanent)game.Place(wrong, "Craw Wurm");
            var host = hasRightHost ? (Permanent)game.Place(right, "Siege Mastodon") : null;
            Lands(game, land, 2);
            var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);

            await game.ResolveAsync();

            Assert.Equal(hasRightHost ? ZoneType.Battlefield : ZoneType.Hand, aura.Zone);
            Assert.Same(host, aura.AttachedTo);
            Assert.Empty(bystander.Attachments);
        }
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task Murder_IsNotCast_WhenOnlyItsOwnCreatureCouldDie(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        Lands(game, "Swamp", 3);
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);

        await game.ResolveAsync();

        own.Zone.Should().Be(ZoneType.Battlefield);
        murder.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task WalkingBallista_IsNotCast_ForZero(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var ballista = game.Place(game.Alice, "Walking Ballista", ZoneType.Hand);

        await game.ResolveAsync();

        ballista.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task NightsWhisper_IsHeld_AtTwoLife(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats, life: 2);
        Lands(game, "Swamp", 2);
        var whisper = game.Place(game.Alice, "Night's Whisper", ZoneType.Hand);

        await game.ResolveAsync();

        whisper.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task NightsWhisper_IsHeld_WhenFree_AtTwoLife(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats, life: 2);
        var whisper = game.Place(game.Alice, "Night's Whisper", ZoneType.Hand);

        await CastExpertiseAsync(game);

        whisper.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task Pacifism_IsNotCast_WithOnlyItsOwnCreature(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        Lands(game, "Plains", 2);
        var aura = game.Place(game.Alice, "Pacifism", ZoneType.Hand);

        await game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task Pacifism_GoesOnAnOpposingCreature(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var theirs = game.Place(game.Players[seats - 1], "Hill Giant", ZoneType.Battlefield);
        Lands(game, "Plains", 2);
        var aura = (Permanent)game.Place(game.Alice, "Pacifism", ZoneType.Hand);

        await game.ResolveAsync();

        aura.AttachedTo.Should().BeSameAs(theirs);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task Rancor_GoesOnItsOwnCreature_AndIsHeldWithout(bool clientBot, int seats)
    {
        foreach (var owned in new[] { false, true })
        {
            using var game = Seated(clientBot, seats);
            var own = owned ? game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield) : null;
            game.Place(game.Players[seats - 1], "Hill Giant", ZoneType.Battlefield);
            Lands(game, "Forest", 1);
            var aura = (Permanent)game.Place(game.Alice, "Rancor", ZoneType.Hand);

            await game.ResolveAsync();

            if (own is null) aura.Zone.Should().Be(ZoneType.Hand);
            else aura.AttachedTo.Should().BeSameAs(own);
        }
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AFreeAura_GoesOnTheRightSide(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var aura = game.Place(game.Alice, "Pacifism", ZoneType.Hand);

        await CastExpertiseAsync(game);

        aura.Zone.Should().Be(ZoneType.Hand);
        own.Zone.Should().Be(ZoneType.Battlefield);
    }

    // An Aura that enchants a card in a graveyard has no side: "-1/-0" is the price of the creature it returns.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnimateDead_IsCast_OnTheOnlyCreatureCard_ItsOwn(bool clientBot, int seats)
    {
        foreach (var free in new[] { false, true })
        {
            using var game = Seated(clientBot, seats);
            var dead = game.Place(game.Alice, "Craw Wurm", ZoneType.Graveyard);
            var aura = game.Place(game.Alice, "Animate Dead", ZoneType.Hand);
            if (free) await CastExpertiseAsync(game);
            else Lands(game, "Swamp", 2);

            await game.ResolveAsync();

            aura.Zone.Should().Be(ZoneType.Battlefield, "free: {0}", free);
            dead.Zone.Should().Be(ZoneType.Battlefield, "free: {0}", free);
        }
    }

    // No effect data says what these do: their text does, to both bots alike.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ARemovalReadFromItsText_IsHeld_WithOnlyItsOwnToTake(bool clientBot, int seats)
    {
        foreach (var name in new[] { "Path to Exile", "Beast Within", "Snapback", "Hagra Mauling", "Wear // Tear" })
        {
            using var game = Seated(clientBot, seats);
            var own = game.Place(game.Alice, "Ornithopter", ZoneType.Battlefield);
            foreach (var land in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest" }) Lands(game, land, 2);
            game.Place(game.Alice, name, ZoneType.Hand);

            await game.ResolveAsync();

            own.Zone.Should().Be(ZoneType.Battlefield, name);
        }
    }

    // Exiling a card of its own graveyard costs little, and the spell says what for (Cling to Dust: a card or 3 life).
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ACardExiledFromAGraveyard_MayBeItsOwn(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Craw Wurm", ZoneType.Graveyard);
        Lands(game, "Swamp", 1);
        var spell = game.Place(game.Alice, "Cling to Dust", ZoneType.Hand);

        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        own.Zone.Should().Be(ZoneType.Exile);
    }

    // The client's bot is offered the halves and the adventure, and judges each as the spell it announces.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AtPriority_TheClientBotCastsTheHalfThatHasAUse(int seats)
    {
        using var game = Seated(clientBot: true, seats);
        var own = game.Place(game.Alice, "Bonesplitter", ZoneType.Battlefield);
        var theirs = game.Place(game.Players[seats - 1], "Glorious Anthem", ZoneType.Battlefield);
        Lands(game, "Plains", 2);
        Lands(game, "Mountain", 2);
        game.Place(game.Alice, "Wear // Tear", ZoneType.Hand);

        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        own.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task BothBotsUseExplosionWhenItIsTheBetterLegalHalf(bool clientBot, int seats)
    {
        await ExplosionWithOrWithoutACopyTarget(clientBot, seats, false);
        await ExplosionWithOrWithoutACopyTarget(clientBot, seats, true);
        await ExplosionWithOrWithoutACopyTarget(clientBot, seats, false, ZoneType.Graveyard);
    }

    private static async Task ExplosionWithOrWithoutACopyTarget(bool clientBot, int seats, bool copyTarget, ZoneType zone = ZoneType.Hand)
    {
        using var game = Seated(clientBot, seats);
        var pair = game.Place(game.Alice, "Expansion // Explosion", zone);
        if (zone == ZoneType.Graveyard) pair.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost);
        game.Bob.LoseLife(18);
        Lands(game, "Island", 3);
        Lands(game, "Mountain", 3);
        if (copyTarget)
        {
            var opt = game.Place(game.Bob, "Opt", ZoneType.Hand);
            game.AddMana(game.Bob, "U");
            Assert.True(await game.CastAsync(game.Bob, opt));
            var ways = Majik.Core.Api.PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
            Assert.NotNull(ways.CastOptions);
            Assert.Equal(2, ways.CastOptions.Count(way => way.CardInstanceId == pair.InstanceId));
        }
        var names = new List<string>();
        game.Services.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (ReferenceEquals(e.Spell.Card, pair)) names.Add(pair.Name);
        });

        await game.ResolveAsync();

        names.Should().Equal("Explosion");
        pair.Zone.Should().Be(zone == ZoneType.Graveyard ? ZoneType.Exile : ZoneType.Graveyard);
    }

    // CR 601.2c: the damage is for an opponent though the spell also helps its caster, on a split card's half as on any card.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ASpellThatHarmsItsTargetAndHelpsItsCaster_IsAimedAtAnOpponent(bool clientBot, int seats)
    {
        foreach (var name in new[] { "Integrity // Intervention", "Warleader's Helix" })
        {
            using var game = Seated(clientBot, seats);
            game.Place(game.Alice, name, ZoneType.Hand);
            Lands(game, "Mountain", 2);
            Lands(game, "Plains", 2);

            await game.ResolveAsync();

            game.Alice.LifeTotal.Should().BeGreaterThan(20, name);
            game.Players.Skip(1).Should().ContainSingle(player => player.LifeTotal < 20, name);
        }
    }

    // CR 601.2b-c, 709.3a: X and both targets are chosen for the half announced, not for the other one.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ExplosionDamagesAnOpponent_AndDrawsForItsCaster(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        game.Place(game.Alice, "Expansion // Explosion", ZoneType.Hand);
        Lands(game, "Island", 4);
        Lands(game, "Mountain", 3);

        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        game.Alice.Zones.Library.Count.Should().Be(7);
        game.Players.Skip(1).Should().ContainSingle(player => player.LifeTotal == 17);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Explosion_IsHeld_WhenXCouldOnlyBeZero(int seats)
    {
        using var game = Seated(clientBot: true, seats);
        var pair = game.Place(game.Alice, "Expansion // Explosion", ZoneType.Hand);
        Lands(game, "Island", 2);
        Lands(game, "Mountain", 2);

        await game.ResolveAsync();

        pair.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task Repudiate_IsNotCast_OnItsCastersOwnAbility(bool clientBot, int seats)
    {
        foreach (var own in new[] { true, false })
        {
            using var game = Seated(clientBot, seats);
            var pair = game.Place(game.Alice, "Repudiate // Replicate", ZoneType.Hand);
            Lands(game, "Island", 2);
            var owner = own ? game.Alice : game.Bob;
            game.SetTurn(game.Bob);
            await game.EnterAsync(owner, "Elvish Visionary");

            await game.ResolveAsync();

            pair.Zone.Should().Be(own ? ZoneType.Hand : ZoneType.Graveyard);
            owner.Zones.Library.Count.Should().Be(own ? 9 : 10);
        }
    }

    [Fact]
    public void AnAdventureAtPriority_IsJudgedAsTheAdventure()
    {
        foreach (var (theirs, offered) in new[] { (false, false), (true, true) })
        {
            using var game = Seated(clientBot: true, seats: 2);
            game.Place(game.Alice, "Centaur Courser", ZoneType.Battlefield);
            if (theirs) game.Place(game.Bob, "Hill Giant", ZoneType.Battlefield);
            Lands(game, "Swamp", 3);
            var rider = game.Place(game.Alice, "Murderous Rider", ZoneType.Hand);

            var casts = LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice).OfType<PriorityAction.CastSpell>()
                .Where(cast => ReferenceEquals(cast.Card, rider)).ToList();

            casts.Should().Contain(cast => cast.AlternativeCost == null, "the creature itself has a use");
            casts.Exists(cast => cast.AlternativeCost is IFaceCastCost).Should().Be(offered, "theirs {0}", theirs);
        }
    }

    [Theory]
    [InlineData("Pacifism", TargetPolarity.Harmful)]
    [InlineData("Luminous Bonds", TargetPolarity.Harmful)]
    [InlineData("Dead Weight", TargetPolarity.Harmful)]
    [InlineData("Cursed Flesh", TargetPolarity.Harmful)]
    [InlineData("Kenrith's Transformation", TargetPolarity.Harmful)]
    [InlineData("Guard Duty", TargetPolarity.Harmful)]
    [InlineData("Immolation", TargetPolarity.Harmful)]
    [InlineData("Spreading Seas", TargetPolarity.Harmful)]
    [InlineData("Sea's Claim", TargetPolarity.Harmful)]
    [InlineData("Lush Growth", TargetPolarity.Beneficial)]
    [InlineData("Nylea's Presence", TargetPolarity.Beneficial)]
    [InlineData("Twisted Experiment", TargetPolarity.Beneficial)]
    [InlineData("Defensive Stance", TargetPolarity.Beneficial)]
    [InlineData("Seeker", TargetPolarity.Beneficial)]
    [InlineData("Rancor", TargetPolarity.Beneficial)]
    [InlineData("Utopia Sprawl", TargetPolarity.Beneficial)]
    [InlineData("Animate Dead", TargetPolarity.Unknown)]
    public void AnAurasSide(string name, TargetPolarity side)
    {
        using var game = new TestGame();
        var aura = game.Place(game.Alice, name, ZoneType.Hand);
        var request = game.Context(game.Alice).SpellDefinitions!(aura, game.Alice)!.TargetRequests[0];

        TargetEffect.OfSpell(aura, request, 0, 1).Polarity.Should().Be(side);
    }

    // Cards with no Oracle text to read: only their definitions say what they do.
    [Theory]
    [InlineData("weakens", TargetPolarity.Harmful)]
    [InlineData("strengthens", TargetPolarity.Beneficial)]
    [InlineData("pins", TargetPolarity.Harmful)]
    [InlineData("sets a land type", TargetPolarity.Harmful)]
    public void AnAurasSide_IsReadFromItsDefinition(string does, TargetPolarity side)
    {
        using var game = new TestGame();
        AbilityDef ability = does switch
        {
            "weakens" => new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo, new LayerPart.PtModify(PtFormula.Of(-2, -2)))),
            "strengthens" => new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo, new LayerPart.PtModify(PtFormula.Of(2, 2)))),
            "sets a land type" => new AbilityDef.Static(ContinuousEffectDef.Of(
                Selector.AttachedToMatching(ObjectFilter.Is(CardType.Land)),
                new LayerPart.Type(TypeChange.SetLandTypes(CardSubtype.Island)))),
            _ => new Majik.Core.Effects.RuleEffects.StaticCombatRule(Selector.AttachedTo, Seq.Of<RuleChange>(new RuleChange.CantBlock())),
        };
        var aura = DefinitionBuild.Build(CardDefinition.Enchantment($"Fixture Aura that {does}", "{W}")
            .WithSubtype(CardSubtype.Aura)
            .WithAbility(ability).Build(), game.Alice);
        var known = game.Place(game.Alice, "Pacifism", ZoneType.Hand);
        var request = game.Context(game.Alice).SpellDefinitions!(known, game.Alice)!.TargetRequests[0];

        TargetEffect.OfSpell(aura, request, 0, 1).Polarity.Should().Be(side);
    }

    // The judge reads the filter for the phrase, which costs far less: they must name the same permanents.
    [Fact]
    public void TargetCreature_IsTheSamePool_ByItsPhraseAndByItsFilter()
    {
        using var game = new TestGame();
        foreach (var player in game.Players)
            foreach (var name in new[] { "Grizzly Bears", "Ornithopter", "Mishra's Factory", "Glorious Anthem", "Bonesplitter", "Dryad Arbor", "Smuggler's Copter" })
                game.Place(player, name, ZoneType.Battlefield);
        var card = game.Place(game.Alice, "Pacifism", ZoneType.Hand);
        var chooser = new TargetChooser(game.Alice, card, SourceIsSpell: true);
        var phrase = TargetSpec.Target("target creature");
        phrase.Filter.Should().Be(CastJudge.CreaturePhrase);

        var filtered = TargetEvaluator.Pool(phrase with { Filter = CastJudge.Creatures }, game.Context(game.Alice), chooser);

        filtered.Should().HaveCount(6).And.Equal(TargetEvaluator.Pool(phrase, game.Context(game.Alice), chooser));
    }

    // CR 700.2: what the choice of a mode asks of the judge, with the mode's own effect and targets.
    [Fact]
    public void OneModeOfAModalSpell_IsJudgedByItself()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var charm = game.Place(game.Alice, "Abrade", ZoneType.Hand);
        var modal = game.Context(game.Alice).SpellDefinitions!(charm, game.Alice)!;
        modal.Modes.Should().HaveCount(2);
        bool Wrong() => CastJudge.OnlyReachesTheWrongSide(new EffectDef.Destroy(new Affected.Target(0)),
            [modal.TargetRequests[0]], charm, game.Context(game.Alice));

        Wrong().Should().BeTrue();
        game.Place(game.Bob, "Hill Giant", ZoneType.Battlefield);
        Wrong().Should().BeFalse();
    }

    // ── cast as something resolves: which way (CR 601.2b, 608.2g) ────────────

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task MurderousRider_WithOnlyItsOwnCreature_EntersAsTheCreature(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Centaur Courser", ZoneType.Battlefield);
        var rider = game.Place(game.Alice, "Murderous Rider", ZoneType.Hand);

        await CastExpertiseAsync(game);

        own.Zone.Should().Be(ZoneType.Battlefield);
        rider.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task MurderousRider_IsSwiftEnd_AgainstAnOpposingCreature(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var theirs = game.Place(game.Players[seats - 1], "Hill Giant", ZoneType.Battlefield);
        var rider = game.Place(game.Alice, "Murderous Rider", ZoneType.Hand);

        await CastExpertiseAsync(game);

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        own.Zone.Should().Be(ZoneType.Battlefield);
        rider.Zone.Should().Be(ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(18);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task WearAndTear_CastsTheUsefulHalf(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Bonesplitter", ZoneType.Battlefield);
        var theirs = game.Place(game.Players[seats - 1], "Glorious Anthem", ZoneType.Battlefield);
        var split = game.Place(game.Alice, "Wear // Tear", ZoneType.Hand);

        await CastExpertiseAsync(game);

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        own.Zone.Should().Be(ZoneType.Battlefield);
        split.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ACardTooBigOnItsFront_IsCastTheWayThatFits(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        // Beck // Call is a card of mana value 8 in hand (CR 709.4d); Beck alone is 2.
        var split = game.Place(game.Alice, "Beck // Call", ZoneType.Hand);

        await CastExpertiseAsync(game);

        split.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AFreeHalfWithNoDefinitionStaysInHandForEitherBot(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var split = game.Place(game.Alice, "Breaking // Entering", ZoneType.Hand);

        await CastExpertiseAsync(game);

        split.Zone.Should().Be(ZoneType.Hand);
    }
}
