using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The printed cards of the restriction row in games their line proofs do not play: an object that left and came
/// back, copies, a change of control, both colours of a hybrid spell, menace and attacks on permanents.</summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("a source or target that left and came back, before and after the trigger resolved, which its line game does not play, "
    + "and the spells of another kind or player that do not set it off")]
public sealed class TriggeredCombatRestrictionCardsInAGameTests
{
    private static TestGame Table(int seats) => new(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
        seats > 2 ? new TestSeat(Deck: ScenarioKit.Library) : null, dave: seats > 3 ? new TestSeat(Deck: ScenarioKit.Library) : null,
        playersGame: true);

    private static bool Has(TestGame game, Permanent card, CombatRestriction restriction) =>
        game.Services.Effects.HasRestriction(card, restriction);

    private static async Task Cast(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        game.AddMana(caster, mana);
        Assert.True(await game.CastAsync(caster, game.Place(caster, name, ZoneType.Hand), targets), name);
    }

    private static async Task Stack(TestGame game) =>
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(
            game.Alice, game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context()));

    private static async Task ResolveTop(TestGame game) =>
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());

    // CR 400.7. Neither a waiting trigger nor a restriction already made reaches the object that came back.
    [Theory]
    [InlineData("Elusive Spellfist", 2, true)]
    [InlineData("Elusive Spellfist", 4, false)]
    [InlineData("TVA Bureaucrat", 4, true)]
    [InlineData("TVA Bureaucrat", 2, false)]
    public async Task AReturnedSourceIsANewObject(string name, int seats, bool waiting)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, name);
        var wall = (Permanent)game.Place(game.Players[^1], "Wall of Wood");
        var original = source.Ref;
        await Cast(game, game.Alice, "Fog", "G");
        await Stack(game);
        if (!waiting)
        {
            await ResolveTop(game);
            Assert.Equal(2, source.GetEffectivePower());
            Assert.False(CombatRestrictionGames.Offered(game, wall, source));
        }
        ScenarioKit.Leave(game, source, ZoneType.Exile);
        game.MoveOntoBattlefield(game.Alice, source);
        await game.ResolveAsync();
        Assert.NotEqual(original, source.Ref);
        Assert.Equal(1, source.GetEffectivePower());
        Assert.True(CombatRestrictionGames.Offered(game, wall, source));
    }

    // CR 400.7, 608.2b. The same for a chosen target, whichever side of the table it is on.
    [Theory]
    [InlineData("Goblin Battle Jester", "Raging Goblin", "R", 2, true)]
    [InlineData("Goblin Battle Jester", "Raging Goblin", "R", 4, false)]
    [InlineData("Smelt-Ward Minotaur", "Fog", "G", 4, true)]
    [InlineData("Smelt-Ward Minotaur", "Fog", "G", 2, false)]
    [InlineData("Kami of Fire's Roar", "Lava Spike", "R", 4, true)]
    [InlineData("Kami of Fire's Roar", "Lava Spike", "R", 2, false)]
    public async Task AReturnedTargetCanBlock(string name, string spell, string mana, int seats, bool waiting)
    {
        using var game = Table(seats);
        game.Place(game.Alice, name);
        var attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        var foe = game.Players[^1];
        var target = (Permanent)game.Place(foe, "Wall of Wood");
        var other = (Permanent)game.Place(foe, "Horned Turtle");
        if (spell == "Lava Spike") game.Script(game.Alice).QueueTargets([game.Bob]);
        await Cast(game, game.Alice, spell, mana);
        game.Script(game.Alice).QueueTargets([target]);
        await Stack(game);
        if (!waiting)
        {
            await ResolveTop(game);
            Assert.False(CombatRestrictionGames.Offered(game, target, attacker));
            Assert.True(CombatRestrictionGames.Offered(game, other, attacker));
        }
        ScenarioKit.Leave(game, target, ZoneType.Exile);
        game.MoveOntoBattlefield(foe, target);
        await game.ResolveAsync();
        Assert.True(CombatRestrictionGames.Offered(game, target, attacker));
        Assert.True(CombatRestrictionGames.Offered(game, other, attacker));
    }

    // CR 603.2, 109.5. The caster's own spells only, and only of the printed kind.
    [Theory]
    [InlineData("Elusive Spellfist", "Grizzly Bears", "1G")]
    [InlineData("TVA Bureaucrat", "Memnite", "")]
    [InlineData("Goblin Battle Jester", "Fog", "G")]
    [InlineData("Smelt-Ward Minotaur", "Sol Ring", "1")]
    [InlineData("Kami of Fire's Roar", "Shock", "R")]
    public async Task AnotherKindOfSpellOrAnotherPlayersIsNoEvent(string name, string near, string mana)
    {
        using var game = Table(4);
        game.Place(game.Alice, name);
        await Cast(game, game.Alice, near, mana == "" ? "C" : mana, near == "Shock" ? [game.Bob] : []);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Lava Spike", "R", game.Alice);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    // CR 105.2, 603.2. A spell that is both colours sets off both abilities.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AntManGrowsAndSlipsPastWhenTheSpellIsGreenAndBlue(int seats)
    {
        using var game = Table(seats);
        var antMan = (Permanent)game.Place(game.Alice, "Ant-Man, Reformed Rogue");
        var wall = (Permanent)game.Place(game.Players[^1], "Wall of Wood");
        await Cast(game, game.Alice, "Growth Spiral", "GU");
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(2, antMan.GetEffectivePower());
        Assert.True(antMan.HasEffectiveKeyword("Trample"));
        Assert.False(CombatRestrictionGames.Offered(game, wall, antMan));
        await Cast(game, game.Alice, "Opt", "U");
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(1, antMan.GetEffectivePower());
    }

    // CR 603.2, 109.5. "You" is the controller now, and only the artifacts of that player count.
    [Fact]
    public async Task AStolenCannoneerWatchesTheThiefsArtifacts()
    {
        using var game = Table(4);
        var kappa = ScenarioKit.Steal(game, game.Alice, game.Bob, "Kappa Cannoneer");
        await game.ResolveAsync();
        var before = kappa.Counters.Count(CounterType.PlusOnePlusOne);
        await game.EnterAsync(game.Alice, "Sol Ring");
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.EnterAsync(game.Bob, "Sol Ring");
        await game.ResolveAsync();
        Assert.Equal(before + 1, kappa.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(Has(game, kappa, CombatRestriction.CannotBeBlocked));
    }

    // CR 707.2, 603.6a. A copy is "this creature" for its own ability and "another artifact" for the original.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheCannoneerAndTheOriginalEachChangeThemselves(int seats)
    {
        using var game = Table(seats);
        var kappa = (Permanent)game.Place(game.Alice, "Kappa Cannoneer");
        game.Script(game.Alice).QueueFromPile(_ => kappa);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        foreach (var each in new[] { kappa, copy })
        {
            Assert.Equal(1, each.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.True(Has(game, each, CombatRestriction.CannotBeBlocked));
        }
        // CR 702.21a. The copied ward works for the copy.
        await Cast(game, game.Bob, "Shock", "R", copy);
        await game.ResolveAsync();
        Assert.Equal(0, ((Creature)copy).Damage);
    }

    // CR 702.21a, 601.2f. The paid ward lets the spell through.
    [Fact]
    public async Task APaidWardLetsTheSpellResolve()
    {
        using var game = Table(4);
        var kappa = (Permanent)game.Place(game.Alice, "Kappa Cannoneer");
        game.AddMana(game.Bob, "4");
        game.Script(game.Bob).QueueYesNo(true);
        await Cast(game, game.Bob, "Shock", "R", kappa);
        await game.ResolveAsync();
        Assert.Equal(2, ((Creature)kappa).Damage);
    }

    // CR 508.1b, 509.1a. The restriction is the attacker's, whatever it attacks.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NoBlockIsPossibleOnAnAttackAtAPlaneswalker(int seats)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var kappa = (Permanent)game.Place(game.Alice, "Kappa Cannoneer");
        kappa.ClearSummoningSickness();
        var walker = (Permanent)game.Place(foe, "Karn Liberated");
        var wall = (Permanent)game.Place(foe, "Wall of Wood");
        await game.EnterAsync(game.Alice, "Sol Ring");
        await game.ResolveAsync();
        var loyalty = walker.Counters.Count(CounterType.Loyalty);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(kappa, walker)]));
        var blocks = game.Record<Majik.Core.Domain.DomainEvents.CreatureBlocksEvent>();
        Assert.False(CombatRestrictionGames.Offered(game, wall, kappa));
        await game.RunTurnAsync(game.Alice);
        Assert.Empty(blocks);
        Assert.Equal(loyalty - 5, walker.Counters.Count(CounterType.Loyalty));
    }

    // CR 603.6c, 603.10a, 608.2c. The graveyard is its owner's, and with Neva gone the scry is still done.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NevaCountsAnEnchantmentYouControlButDoNotOwn(bool dies)
    {
        using var game = Table(4);
        var neva = (Permanent)game.Place(game.Alice, "Neva, Stalked by Nightmares");
        var borrowed = ScenarioKit.Steal(game, game.Bob, game.Alice, "Glorious Anthem");
        var theirs = game.Place(game.Bob, "Glorious Anthem");
        ScenarioKit.Leave(game, theirs);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        ScenarioKit.Leave(game, borrowed);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await Stack(game);
        if (dies)
        {
            ScenarioKit.Leave(game, neva);
            game.MoveOntoBattlefield(game.Alice, neva);
        }
        var looks = game.Record<Majik.Core.Events.KeywordActionEvent>();
        await game.ResolveAsync();
        Assert.Contains(looks, e => e.Player == game.Alice);
        Assert.Equal(dies ? 0 : 1, neva.Counters.Count(CounterType.PlusOnePlusOne));
        // CR 509.1b, 702.111b. Menace stays a restriction of its own.
        var one = (Permanent)game.Place(game.Bob, "Wall of Wood");
        var alone = new BlockRequest(game.Bob, [neva], CombatDeclarationRules.EligibleBlockers(game.Bob, game.Services.Effects),
            game.Services.Effects, game.Services.AttackRestrictions).Check(new BlockPlan([new BlockerDeclaration(one, neva)]));
        Assert.NotNull(alone);
    }

    // CR 509.1b. Menace needs two blockers; "can't be blocked" leaves no legal number of them.
    [Fact]
    public async Task UnblockableOutdoesMenace()
    {
        using var game = Table(2);
        var eye = (Permanent)game.Place(game.Alice, "Private Eye");
        eye.AddAbility(new KeywordAbility("Menace", eye, game.Alice));
        Permanent[] walls = [(Permanent)game.Place(game.Bob, "Wall of Wood"), (Permanent)game.Place(game.Bob, "Horned Turtle")];
        BlockRequest Ask() => new(game.Bob, [eye], CombatDeclarationRules.EligibleBlockers(game.Bob, game.Services.Effects),
            game.Services.Effects, game.Services.AttackRestrictions);
        var both = new BlockPlan([.. walls.Select(wall => new BlockerDeclaration(wall, eye))]);
        Assert.Null(Ask().Check(both));
        game.Script(game.Alice).QueueTargets([eye]);
        await Cast(game, game.Alice, "Divination", "2U");
        await game.ResolveAsync();
        Assert.NotNull(Ask().Check(both));
    }

    // CR 111.1, 603.3d. Only a token of yours, at the beginning of your combat and not another player's.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TemmetSendsATokenPast(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Temmet, Vizier of Naktamun");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var token = TokenFactory.CreateCopies(bear, game.Alice, 1, game.Services.Zones).Single();
        token.ClearSummoningSickness();
        bear.ClearSummoningSickness();
        var theirs = TokenFactory.CreateCopies(bear, game.Bob, 1, game.Services.Zones).Single();
        var wall = (Permanent)game.Place(game.Bob, "Wall of Wood");
        game.Script(game.Alice).QueueTargets([token]);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        await game.ResolveAsync();
        Assert.Equal(3, token.GetEffectivePower());
        Assert.Equal(2, theirs.GetEffectivePower());
        Assert.False(CombatRestrictionGames.Offered(game, wall, token));
        Assert.True(CombatRestrictionGames.Offered(game, wall, bear));
    }

    // CR 608.2c. In a later step "it" is the one object an earlier step changed, however the steps are joined.
    [Theory]
    [InlineData("put a +1/+1 counter on this creature. Then it can't be blocked this turn")]
    [InlineData("put a +1/+1 counter on this creature, then it can't be blocked this turn")]
    [InlineData("put a +1/+1 counter on this creature and it can't be blocked this turn")]
    [InlineData("put a +1/+1 counter on this creature, you gain 1 life, and it can't be blocked this turn")]
    [InlineData("put a +1/+1 counter on this creature. You gain 1 life. It can't be blocked this turn")]
    public void ItIsNeverTheEntrantAfterTheSourceWasChanged(string words)
    {
        var frame = TriggerProductGame.Frame("Whenever another creature you control enters", words);
        Assert.True(TriggerProductGame.Allowed(frame));
        var steps = Assert.IsType<EffectDef.Instructions>(frame.Effect).Steps;
        Assert.IsType<Affected.ThisObject>(steps.OfType<EffectDef.RestrictCombat>().Single().Who);
    }

    // CR 608.2c. A following instruction can change the same target once it has been named.
    [Theory]
    [InlineData("target creature gains flying until end of turn. Put a +1/+1 counter on it")]
    [InlineData("target creature gains flying until end of turn, then put a +1/+1 counter on it")]
    public void BothJoinersKeepTheSameTarget(string words) =>
        Assert.True(TriggerProductGame.Allowed("When this creature enters", words));

    [Theory]
    [InlineData("When this creature enters", "target creature gets +1/+1 until end of turn. You gain 1 life. It can't be blocked this turn")]
    [InlineData("When this creature enters", "target creature gets +1/+1 until end of turn and it can't be blocked this turn")]
    [InlineData("When this creature enters", "create a 1/1 white Soldier creature token. Put a +1/+1 counter on it")]
    public void ItIsNotTheSourceAfterAnotherObject(string head, string words) =>
        Assert.False(TriggerProductGame.Allowed(head, words));
}
