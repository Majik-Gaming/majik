using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The rules of suspected and goaded creatures where cards meet (CR 701.15, 701.60).</summary>
[OwnCardRows("whether the object that came back is suspected depends on what replaced its entry and on its own triggers")]
public sealed class DesignationRulesInAGameTests
{
    static TestGame Four() => new(new(Deck: [.. Enumerable.Repeat("Forest", 10)]), new(Deck: [.. Enumerable.Repeat("Forest", 10)]),
        new(Deck: [.. Enumerable.Repeat("Forest", 10)]), dave: new(Deck: [.. Enumerable.Repeat("Forest", 10)]));

    static bool Marked(Permanent p, bool state) => p.IsSuspected == state && CombatAbilities.HasMenace(p) == state && CombatAbilities.HasCantBlock(p) == state;
    static void Suspect(Permanent p) => Assert.True(SuspectAction.Apply(p, p.Ref));

    static async Task Cast(TestGame g, Player who, string name, string mana, params object[] targets)
    {
        await ScenarioKit.Cast(g, who, name, mana, targets);
        await g.ResolveAsync();
    }

    static async Task Declare(TestGame game, Player controller, Player defender, params Permanent[] attackers)
    {
        using var scope = game.Game.EnterScope();
        var script = game.Script(controller);
        script.QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, defender))]));
        var request = new AttackRequest(controller, attackers, game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var context = new DeclarationContext(controller, script, game.Context(controller), game.Services.Effects, game.Services.EventBus);
        AttackDeclaring.Commit(await AttackDeclaring.RunAsync(request, context, default), game.Game.BeginCombat(controller), context);
    }

    [Fact]
    public async Task LammasuClearsEveryoneAndTheCreatureBlocksInTheSameCombat()
    {
        using var g = Four();
        var attacker = (Permanent)g.Place(g.Alice, "Hill Giant");
        attacker.ClearSummoningSickness();
        var blocker = (Permanent)g.Place(g.Bob, "Grizzly Bears");
        var mine = (Permanent)g.Place(g.Alice, "Grizzly Bears");
        Suspect(blocker); Suspect(mine);
        g.Script(g.Alice).QueueAttackers(new CombatPlan([new(attacker, g.Bob)]));
        g.Script(g.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, attacker)]));
        var once = false;
        g.Services.EventBus.Subscribe<CreatureAttacksEvent>(_ => { if (!once) { once = true; g.Enter(g.Alice, "Absolving Lammasu"); } });
        await g.RunTurnAsync(g.Alice);
        Assert.True(once);
        Assert.True(Marked(mine, false));
        Assert.Equal(ZoneType.Graveyard, blocker.Zone);
    }

    [Fact]
    public async Task ACopyIsNotSuspectedAndTheOriginalKeepsIt()
    {
        using var g = Four();
        var bear = (Permanent)g.Place(g.Bob, "Grizzly Bears");
        Suspect(bear);
        g.Script(g.Alice).QueueFromPile(bear);
        var clone = (Permanent)await g.EnterAsync(g.Alice, "Clone");
        Assert.Equal("Grizzly Bears", clone.GetEffectiveName());
        Assert.True(Marked(clone, false));
        await Cast(g, g.Bob, "Cackling Counterpart", "1UU", bear);
        var token = Assert.Single(g.Bob.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        Assert.Equal("Grizzly Bears", token.GetEffectiveName());
        Assert.True(Marked(token, false));
        Assert.True(Marked(bear, true));
    }

    [Fact]
    public async Task SuspectingAgainGivesNoNewTimestamp()
    {
        using var g = Four();
        var bear = (Permanent)g.Place(g.Alice, "Grizzly Bears");
        Suspect(bear);
        g.Services.Effects.Register(AbilityEffects.LoseAll(bear));
        g.Script(g.Alice).QueueTargets([bear]);
        await g.EnterAsync(g.Alice, "Clandestine Meddler");
        await g.ResolveAsync();
        Assert.True(bear.IsSuspected);
        Assert.False(CombatAbilities.HasMenace(bear));
        Assert.False(CombatAbilities.HasCantBlock(bear));
    }

    [Theory]
    [InlineData("Grizzly Bears", null, true)]
    [InlineData("Grizzly Bears", "Containment Priest", false)]
    [InlineData("Heliod, Sun-Crowned", null, false)]
    [InlineData("Person of Interest", null, true)]
    [InlineData("Absolving Lammasu", null, false)]
    public async Task ItDoesntAddUpSuspectsTheReturnedObject(string card, string? other, bool suspected)
    {
        using var g = Four();
        if (other is not null) g.Place(g.Bob, other);
        var dead = (Permanent)g.Place(g.Alice, card, ZoneType.Graveyard);
        await Cast(g, g.Alice, "It Doesn't Add Up", "3BB", dead);
        Assert.Equal(other is null ? ZoneType.Battlefield : ZoneType.Exile, dead.Zone);
        Assert.Equal(suspected, dead.IsSuspected);
        Assert.Equal(suspected, CombatAbilities.HasMenace(dead));
        if (other is not null)
        {
            g.Services.Zones.MoveCard(dead, ZoneType.Exile, ZoneType.Hand, g.Alice);
            Assert.False(dead.IsSuspected);
        }
    }

    [Fact]
    public async Task TheJugglersPriceTakesTheDesignationNotMenace()
    {
        using var g = Four();
        var juggler = (Permanent)g.Place(g.Alice, "Rune-Brand Juggler");
        juggler.ClearSummoningSickness();
        var menace = (Permanent)g.Place(g.Alice, "Boggart Brute");
        var target = (Permanent)g.Place(g.Bob, "Colossal Dreadmaw");
        var ability = Assert.Single(juggler.Abilities.OfType<ActivatedAbility>());
        g.AddMana(g.Alice, "3BR");
        Assert.True(CombatAbilities.HasMenace(menace));
        Assert.False(await g.ActivateAsync(g.Alice, ability, [target]));
        Assert.Equal(ZoneType.Battlefield, menace.Zone);
        var theirs = (Permanent)g.Place(g.Bob, "Hill Giant"); Suspect(theirs);
        Assert.False(await g.ActivateAsync(g.Alice, ability, [target]));
        var bear = (Permanent)g.Place(g.Alice, "Grizzly Bears"); Suspect(bear);
        g.Services.Effects.Register(AbilityEffects.LoseAll(bear));
        Assert.False(CombatAbilities.HasMenace(bear));
        Assert.True(await g.ActivateAsync(g.Alice, ability, [target]));
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        await g.ResolveAsync();
        Assert.Equal(1, target.GetEffectivePower());
    }

    [Fact]
    public async Task CoronationLeavesAnIllegalTargetAlone()
    {
        using var g = Four();
        var a = (Permanent)g.Place(g.Bob, "Grizzly Bears");
        var b = (Permanent)g.Place(g.Carol, "Hill Giant");
        var spell = g.Place(g.Alice, "Coronation of Chaos", ZoneType.Hand);
        g.AddMana(g.Alice, "2R");
        g.Script(g.Alice).QueueTargets([a, b]);
        Assert.True(await g.CastAsync(g.Alice, spell));
        g.Services.Effects.Register(TypeEffects.NotACreature(a));
        await g.ResolveAsync();
        Assert.False(g.Game.IsGoadedBy(g.Alice, a));
        Assert.True(g.Game.IsGoadedBy(g.Alice, b));
        Assert.True(MayBlock(g, a));
        Assert.False(MayBlock(g, b));
    }

    [Fact]
    public async Task SleuthInvestigatesOnceForEachAndKeepsStaticGoads()
    {
        using var g = Four();
        var sleuth = (Permanent)g.Place(g.Alice, "Serene Sleuth");
        var a = (Permanent)g.Place(g.Alice, "Grizzly Bears");
        var b = (Permanent)g.Place(g.Alice, "Hill Giant");
        var foe = (Permanent)g.Place(g.Carol, "Hill Giant");
        g.Game.Goad(g.Bob, a); g.Game.Goad(g.Carol, a);
        g.Game.Goad(g.Bob, foe);
        g.SetTurn(g.Bob);
        await Cast(g, g.Bob, "Incriminating Impetus", "2R", b);
        Assert.True(g.Game.IsGoadedBy(g.Bob, b));
        var before = Clues();
        g.SetTurn(g.Alice);
        await g.BeginStepAsync(StepStateType.BeginningOfCombat);
        await g.ResolveAsync();
        Assert.Equal(before + 2, Clues());
        Assert.Null(g.Game.GoaderIdsInTurnOrder(a));
        Assert.Equal([g.Bob.Id], g.Game.GoaderIdsInTurnOrder(b));
        Assert.True(g.Game.IsGoadedBy(g.Bob, foe));
        int Clues() => g.Alice.Zones.Battlefield.CardsView.Count(c => c.Name == "Clue Token");
    }

    [Fact]
    public async Task KaimaCountsOnlyWhatItGoaded()
    {
        using var g = Four();
        var kaima = (Permanent)g.Place(g.Alice, "Kaima, the Fractured Calm");
        var b = (Permanent)g.Place(g.Bob, "Hill Giant");
        var c = (Permanent)g.Place(g.Carol, "Hill Giant");
        g.Game.Goad(g.Players[3], c);
        await Cast(g, g.Alice, "Holy Strength", "W", b);
        await Cast(g, g.Alice, "Holy Strength", "W", c);
        g.SetTurn(g.Alice);
        await g.BeginStepAsync(StepStateType.End);
        await g.ResolveAsync();
        Assert.Equal(2, kaima.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal([g.Alice.Id, g.Players[3].Id], g.Game.GoaderIdsInTurnOrder(c)!);
        g.SetTurn(g.Alice);
        await g.BeginStepAsync(StepStateType.End);
        await g.ResolveAsync();
        Assert.Equal(2, kaima.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task AnAttackOnAPlaneswalkerNamesItsController()
    {
        using var g = Four();
        var peacock = (Permanent)g.Place(g.Alice, "Coveted Peacock"); peacock.ClearSummoningSickness();
        var walker = g.Place(g.Carol, "Jace Beleren");
        var bob = (Permanent)g.Place(g.Bob, "Hill Giant");
        var carol = (Permanent)g.Place(g.Carol, "Hill Giant");
        g.SetTurn(g.Alice, StepStateType.DeclareAttackers);
        g.Script(g.Alice).OtherOptionalAnswer = () => true;
        g.Script(g.Alice).OtherDeclarativeYesNoAnswer = _ => true;
        TargetRequest? seen = null;
        g.Script(g.Alice).OtherTargets = r => { seen = r; return [carol]; };
        g.Script(g.Alice).QueueAttackers(new CombatPlan([new(peacock, walker)]));
        await g.RunTurnAsync(g.Alice);
        Assert.NotNull(seen);
        Assert.Equal([carol], seen!.LegalCandidates);
        Assert.True(g.Game.IsGoadedBy(g.Alice, carol));
        Assert.False(g.Game.IsGoadedBy(g.Alice, bob));
    }

    // CR 508.5: a creature removed from combat still names the player it was attacking.
    [Fact]
    public async Task AnAttackerThatLeftStillNamesItsDefendingPlayer()
    {
        using var g = Four();
        var peacock = (Permanent)g.Place(g.Alice, "Coveted Peacock");
        peacock.ClearSummoningSickness();
        g.Place(g.Bob, "Hill Giant");
        var carol = (Permanent)g.Place(g.Carol, "Hill Giant");
        g.SetTurn(g.Alice, StepStateType.DeclareAttackers);
        g.Script(g.Alice).OtherOptionalAnswer = () => true;
        g.Script(g.Alice).OtherDeclarativeYesNoAnswer = _ => true;
        TargetRequest? seen = null;
        g.Script(g.Alice).OtherTargets = request => { seen = request; return [carol]; };
        await Declare(g, g.Alice, g.Carol, peacock);
        g.Leave(peacock, ZoneType.Graveyard);
        await g.ResolveAsync();
        Assert.Equal([carol], seen!.LegalCandidates);
        Assert.True(g.Game.IsGoadedBy(g.Alice, carol));
    }

    [Fact]
    public async Task JamesonMakesOneTreasureForEachAttackerWithMenace()
    {
        using var g = Four();
        var suspect = (Permanent)g.Place(g.Alice, "Grizzly Bears");
        var brute = (Permanent)g.Place(g.Alice, "Boggart Brute");
        var decoy = (Permanent)g.Place(g.Alice, "Hill Giant");
        foreach (var attacker in new[] { suspect, brute, decoy }) attacker.ClearSummoningSickness();
        g.Script(g.Alice).QueueTargets([suspect]);
        await g.EnterAsync(g.Alice, "J. Jonah Jameson");
        await g.ResolveAsync();
        Assert.True(Marked(suspect, true));
        g.SetTurn(g.Alice);
        await Declare(g, g.Alice, g.Bob, suspect, brute, decoy);
        await g.ResolveAsync();
        Assert.Equal(2, g.Alice.Zones.Battlefield.CardsView.Count(card => card.Name == "Treasure Token"));
    }

    static bool MayBlock(TestGame g, Permanent p) =>
        !g.Services.Effects.HasRestriction(p, CombatRestriction.CannotBlock) && !CombatAbilities.HasCantBlock(p);
}
