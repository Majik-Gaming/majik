using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Costs;
using Majik.Core.Payments;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticPlayerFactsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EyekiteCountsOnlyDrawsIncludingBeforeItEntered(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        using var scope = game.Game.EnterScope();
        var draw = ResolutionContext.For(game.Alice, null, game.Context(game.Alice), null);
        await Fx.DrawCardsAsync(game.Alice, 1, draw);
        var kite = Build(game, "Eyekite");
        kite.GetEffectivePower().Should().Be(1);
        var moved = game.Place(game.Alice, "Island", ZoneType.Library);
        game.Services.Zones.MoveCard(moved, ZoneType.Library, ZoneType.Hand, game.Alice);
        kite.GetEffectivePower().Should().Be(1);
        game.Place(game.Alice, "Island", ZoneType.Library);
        await Fx.DrawCardsAsync(game.Alice, 1, draw);
        kite.GetEffectivePower().Should().Be(3);

        var copy = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, kite);
        copy.GetEffectivePower().Should().Be(1, "the copy reads Bob's draws (CR 109.5, 707.2)");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACounteredSpellCountsBeforeTheBonusSourceEnters(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "R");
        game.AddMana(game.Bob, "UU");
        var strike = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        (await game.CastAsync(game.Alice, strike, game.Bob)).Should().BeTrue();
        (await game.CastAsync(game.Bob, counter, game.Services.Stack.GetAll().OfType<Spell>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        strike.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(20);

        var frog = Build(game, "Leapfrog");
        frog.HasEffectiveKeyword("Flying").Should().BeTrue();
        game.Place(game.Bob, "Island", ZoneType.Library);
        await game.RunTurnAsync(game.Bob);
        frog.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLastCardStopsCountingWhileItWaitsOnTheStack(int seats)
    {
        using var game = Table(seats);
        var jester = Build(game, "Demon's Jester");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "R");
        jester.GetEffectivePower().Should().Be(2);

        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();
        bolt.Zone.Should().Be(ZoneType.Stack);
        jester.GetEffectivePower().Should().Be(4);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheKnightsActivationNeedsTwoSpellsCastByItsController(int seats)
    {
        using var game = Table(seats);
        var knight = Build(game, "Xerex Strobe-Knight");
        knight.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        var ability = knight.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();

        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Bob);
        await game.ResolveAsync();
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();
        knight.IsTapped.Should().BeFalse();

        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Bob);
        await game.ResolveAsync();
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        knight.IsTapped.Should().BeTrue();
        await game.ResolveAsync();
        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(card => card.IsToken).Which;
        token.HasEffectiveKeyword("Vigilance").Should().BeTrue();
        (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((2, 2));
    }

    [Fact]
    public void PoisonCountsPerOpponentAndOnlyWhileTheyStillPlay()
    {
        using var game = Table(4);
        var apostle = Build(game, "Apostle of Invasion");
        using var scope = game.Game.EnterScope();
        game.Bob.AddPoisonCounters(2);
        game.Carol.AddPoisonCounters(2);
        apostle.HasEffectiveKeyword("Double strike").Should().BeFalse();

        game.Carol.AddPoisonCounters(1);
        apostle.HasEffectiveKeyword("Double strike").Should().BeTrue();
        var fork = GameStateCloner.Clone(game.Players);
        fork.IsComplete.Should().BeTrue();
        var copy = (Permanent)fork.CardMap[apostle.InstanceId];
        var copiedGame = copy.Controller!.Game!;
        using (copiedGame.EnterScope())
        {
            copiedGame.Leave(fork.PlayerMap[game.Carol], LeaveReason.Conceded);
            copy.HasEffectiveKeyword("Double strike").Should().BeFalse();
        }
        apostle.HasEffectiveKeyword("Double strike").Should().BeTrue();
    }

    [Theory]
    [InlineData(2, "Divinity of Pride", 25, 4, 8)]
    [InlineData(4, "Divinity of Pride", 25, 4, 8)]
    [InlineData(2, "Serra Ascendant", 30, 1, 6)]
    [InlineData(4, "Serra Ascendant", 30, 1, 6)]
    public void AStolenCreatureUsesItsNewControllersLife(int seats, string name, int threshold, int before, int after)
    {
        using var game = Table(seats);
        var creature = Build(game, name);
        using var scope = game.Game.EnterScope();
        game.Alice.SetLifeTotal(threshold - 1);
        game.Bob.SetLifeTotal(threshold);
        creature.GetEffectivePower().Should().Be(before);
        game.Services.Effects.Register(ControlEffects.Gain(creature, game.Bob));
        creature.GetEffectivePower().Should().Be(after);
        game.Bob.LoseLife(1);
        creature.GetEffectivePower().Should().Be(before);
    }

    /// <summary>CR 119.4, 601.2g, 611.3a. Life paid for mana can end a bonus that another mana ability of the payment reads.</summary>
    [Theory]
    [InlineData(29, false, false)]
    [InlineData(30, true, false)]
    [InlineData(31, true, true)]
    public void APaymentKnowsThatPayingLifeEndsABonus(int life, bool lifeLast, bool lifeFirst)
    {
        using var game = Table(2);
        game.Alice.LifeTotal = life;
        game.Place(game.Alice, "Serra Ascendant");
        var caryatid = (Permanent)game.Place(game.Alice, "Ilysian Caryatid");
        caryatid.ClearSummoningSickness();
        var confluence = (Permanent)game.Place(game.Alice, "Mana Confluence");
        var total = TotalCost.OfMana(ManaCost.Parse("RRG"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);

        Payment.IsPayable(total, context).Should().Be(lifeLast);
        Works(caryatid, confluence).Should().Be(lifeLast);
        Works(confluence, caryatid).Should().Be(lifeFirst);

        bool Works(Permanent first, Permanent second) => Uses(first).Any(one => Uses(second).Any(two =>
            Payment.Validate(total, Payment.PlanWith(total, context, [one, two]), context).IsValid));
        static ManaAbilityUse[] Uses(Permanent source) =>
            [.. source.EffectiveAbilities.OfType<ManaAbility>().Select((_, index) => ManaAbilityUse.Of(source, index))];
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LosingLifeInFirstStrikeMakesAlreadyMarkedDamageLethal(int seats)
    {
        using var game = Table(seats);
        var troll = Build(game, "Honor Troll");
        game.Alice.SetLifeTotal(25);
        game.Place(game.Bob, "Mountain", ZoneType.Library);
        var hitter = game.Place(game.Bob, new Creature("First Strike Fixture", "", 3, 5));
        var runner = (Permanent)game.Place(game.Bob, "Youthful Knight");
        using var scope = game.Game.EnterScope();
        hitter.AddAbility(new KeywordAbility("First strike", hitter, game.Bob));
        hitter.ClearSummoningSickness();
        runner.ClearSummoningSickness();
        var blocks = new BlockPlan([new(troll, hitter)]);
        var projected = StaticCombatPolicy.For(game.Bob, forecastAttack: true)!.After([hitter, runner], blocks);
        var firstStrike = projected.TrackPlayerDamage()!;
        firstStrike.Add(game.Bob, game.Alice, runner.GetEffectivePower(), lifelink: false, infect: false);
        projected.AfterDamage(firstStrike).SizeDelta(troll).Toughness.Should().Be(-1);

        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(hitter, game.Alice), new(runner, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(blocks);
        troll.GetEffectiveToughness().Should().Be(4);
        var damage = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Bob);

        game.Alice.LifeTotal.Should().Be(23);
        troll.Zone.Should().Be(ZoneType.Graveyard);
        damage.Should().NotContain(hit => hit.SourceCard == troll);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AnAuraUsesItsControllerEvenOnAnOpposingCreature(int seats)
    {
        using var game = Table(seats);
        var creature = game.Place(game.Bob, new Creature("Opposing Fixture", "", 3, 4));
        using var scope = game.Game.EnterScope();
        var aura = Build(game, "Taste for Mayhem", ZoneType.Hand);
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice,
            auraEntry: AuraEntry.AttachedTo(creature));
        var hand = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        creature.GetEffectivePower().Should().Be(5);
        game.Services.Effects.Register(ControlEffects.Gain(aura, game.Bob));
        creature.GetEffectivePower().Should().Be(7);
        game.Services.Zones.MoveCard(hand, ZoneType.Hand, ZoneType.Graveyard, game.Alice);
        game.Place(game.Bob, "Forest", ZoneType.Hand);
        creature.GetEffectivePower().Should().Be(5);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheBlessingStaysWithItsPlayerWhenTheSourceChangesHands(int seats)
    {
        using var game = Table(seats);
        var aspirant = Build(game, "Skymarcher Aspirant");
        aspirant.HasEffectiveKeyword("Flying").Should().BeFalse();
        var lands = Enumerable.Range(0, 9).Select(_ => (Permanent)game.Place(game.Alice, "Plains")).ToArray();
        aspirant.HasEffectiveKeyword("Flying").Should().BeTrue();

        using var scope = game.Game.EnterScope();
        game.Leave(lands[0], ZoneType.Graveyard);
        aspirant.HasEffectiveKeyword("Flying").Should().BeTrue();
        var steal = ControlEffects.Gain(aspirant, game.Bob);
        game.Services.Effects.Register(steal);
        aspirant.HasEffectiveKeyword("Flying").Should().BeFalse();

        game.Services.Effects.Unregister(steal);
        aspirant.HasEffectiveKeyword("Flying").Should().BeTrue();
        game.Leave(aspirant, ZoneType.Graveyard);
        game.Alice.HasCitysBlessing.Should().BeTrue();
        game.Bob.HasCitysBlessing.Should().BeFalse();
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task StoicSphinxHasHexproofOnlyIfItsControllerHasCastNothing(int seats, bool cast)
    {
        using var game = Table(seats);
        var sphinx = (Permanent)game.Place(game.Alice, "Stoic Sphinx", ZoneType.Hand);
        game.SetTurn(game.Bob);
        if (cast)
        {
            game.AddMana(game.Alice, "2UU");
            (await game.CastAsync(game.Alice, sphinx)).Should().BeTrue("flash lets Alice cast it on Bob's turn");
            await game.ResolveAsync();
        }
        else game.MoveOntoBattlefield(game.Alice, sphinx);

        using var scope = game.Game.EnterScope();
        sphinx.GetEffectivePower().Should().Be(5);
        sphinx.GetEffectiveToughness().Should().Be(3);
        sphinx.HasEffectiveKeyword("Flying").Should().BeTrue();
        Targetability.CanTarget(sphinx, game.Alice, null).Should().BeTrue();
        Targetability.CanTarget(sphinx, game.Bob, null).Should().Be(cast);

        game.Place(game.Alice, "Island", ZoneType.Library);
        await game.RunTurnAsync(game.Alice);
        Targetability.CanTarget(sphinx, game.Bob, null).Should().BeFalse();
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, bolt, game.Alice)).Should().BeTrue();
        Targetability.CanTarget(sphinx, game.Bob, null).Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CombatThatTakesTheMonarchyAlsoTakesAwayTheRegentsProtection(int seats)
    {
        using var game = Table(seats);
        var land = (Permanent)game.Place(game.Alice, "Forest");
        var regent = Build(game, "Dawnglade Regent", ZoneType.Hand);
        using var scope = game.Game.EnterScope();
        game.MoveOntoBattlefield(game.Alice, regent);
        game.Game.Monarch.Should().BeNull();
        Targetability.CanTarget(land, game.Bob, null).Should().BeTrue();

        await game.ResolveAsync();
        game.Game.Monarch.Should().BeSameAs(game.Alice);
        Targetability.CanTarget(land, game.Bob, null).Should().BeFalse();

        var attacker = game.Place(game.Bob, new Creature("Monarch Fixture", "", 1, 1));
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        game.Place(game.Bob, "Forest", ZoneType.Library);
        game.Place(game.Bob, "Forest", ZoneType.Library);
        await game.RunTurnAsync(game.Bob);
        game.Game.Monarch.Should().BeSameAs(game.Bob);
        Targetability.CanTarget(land, game.Bob, null).Should().BeTrue();
    }

    [Theory]
    [InlineData("As long as you've drawn two or more cards this turn, Fixture Drake gets +2/-0.")]
    [InlineData("Hellbent — Fixture Drake has menace as long as you have no cards in hand.")]
    [InlineData("As long as an opponent has three or more poison counters, Fixture Drake has double strike.")]
    [InlineData("As long as you have 30 or more life and an opponent has 10 or less life, Fixture Drake gets +6/+6 and has flying.")]
    [InlineData("Fixture Drake has hexproof as long as you haven't cast a spell this turn.")]
    public void TheStaticRoundTripsAndAnUnknownRiderRefusesTheWholeLine(string text)
    {
        var family = new ConditionalSelfStaticFamily();
        var row = new CardEntity { Name = "Fixture Drake", TypeLine = "Creature", OracleText = text };
        var reading = family.Read(row, PrintedLines.Of(row)[1]);
        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(text);
        family.Uncite(family.Cite(reading!), row).Should().Be(reading);

        row.OracleText = text[..^1] + " and draws a card.";
        family.Read(row, PrintedLines.Of(row)[1]).Should().BeNull();
    }

    [Theory]
    [InlineData("Creature — Human", "As long as you're the monarch, other creatures you control get +2/-0.")]
    [InlineData("Enchantment — Aura", "Hellbent — Enchanted creature gets +3/+0 as long as you have no cards in hand.")]
    [InlineData("Artifact — Equipment", "As long as you have 6 or less life, equipped creature has flying.")]
    public void GroupAndAttachmentBonusesRefuseAnUnknownRider(string type, string text)
    {
        var family = new StaticBonusFamily();
        var row = new CardEntity { Name = "Fixture Source", TypeLine = type, OracleText = text };
        var reading = family.Read(row, PrintedLines.Of(row)[1]);
        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(text);

        row.OracleText = text[..^1] + " and it deals 1 damage to you.";
        family.Read(row, PrintedLines.Of(row)[1]).Should().BeNull();
    }

    private static TestGame Table(int seats) =>
        new(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null);

    private static Permanent Build(TestGame game, string name, ZoneType zone = ZoneType.Battlefield)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = DefinitionGenerator.Generate(row);
        result.Refusals.Should().BeEmpty();
        return game.Place(game.Alice, (Permanent)DefinitionBuild.Build(result.Card!.Definition, game.Alice), zone);
    }
}
