using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cards that create a Role or incubate, where the board changes around the ability: another controller, a
/// host that is a creature for one turn only, a spell that targets several things, and what the bots choose and pay.</summary>
[OwnCardRows("Control changes, hosts that stop being creatures, what a cast spell targets and the bots' choices, which no printed-line game checks.")]
public sealed partial class RoleAndIncubateCardsInAGameTests
{
    private static List<Permanent> Tokens(TestGame game, Func<Permanent, bool> which) => game.Players
        .SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>().Where(p => p.IsToken && which(p)).ToList();

    private static List<Permanent> Roles(TestGame game) => Tokens(game, p => p.HasSubtype(CardSubtype.Role));

    private static List<Permanent> Incubators(TestGame game) => Tokens(game, p => p.Name == "Incubator Token");

    private static Permanent Stolen(TestGame game, Player owner, Player controller, string name) =>
        (Permanent)game.Place(controller, (Card)game.Game.CreateCard(owner, name));

    /// <summary>CR 400.7, 702.26b: "it" has phased out, or is a new object, before its trigger resolves.</summary>
    [Fact]
    public async Task CursedCourtier_PhasedOutOrReturned_TheOldTriggerMakesNoRole()
    {
        using (var game = new TestGame())
        {
            var courtier = (Permanent)game.Enter(game.Alice, "Cursed Courtier");
            courtier.SetPhasedStatus(new(game.Alice.Id));
            await game.ResolveAsync();
            Assert.Empty(Roles(game));
        }
        using (var game = new TestGame())
        {
            var made = game.Record<CardMovedEvent>();
            var courtier = (Permanent)game.Enter(game.Alice, "Cursed Courtier");
            game.Leave(courtier, ZoneType.Hand);
            game.MoveOntoBattlefield(game.Alice, courtier);
            await game.ResolveAsync();
            Assert.Single(made, m => m.Card.Name == "Cursed" && m.ToZone == ZoneType.Battlefield);
        }
    }

    /// <summary>CR 608.2b: "target creature you control" is checked again as the trigger resolves.</summary>
    [Fact]
    public async Task SpitefulHexmage_TheTargetChangesControllerInResponse_NoRole()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Script(game.Alice).OtherTargets = _ => [bears];
        game.Enter(game.Alice, "Spiteful Hexmage");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Effects.Register(ControlEffects.Gain(bears, game.Bob));
            return new PriorityAction.PassAction();
        });
        await game.ResolveAsync();
        Assert.Same(game.Bob, bears.Controller);
        Assert.Empty(Roles(game));
    }

    /// <summary>CR 603.3a, 603.10a, 111.2: a dies trigger belongs to the player who last controlled the permanent, and so
    /// do the targets it may choose and the token.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DiesTriggers_UnderAnotherController_AreThatPlayers(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var parents = Stolen(game, game.Bob, game.Alice, "Protective Parents");
        var defector = Stolen(game, game.Bob, game.Alice, "Infected Defector");
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Hill Giant");
        IReadOnlyList<object>? offered = null;
        game.Script(game.Alice).OtherTargets = r => { offered = [.. r.LegalCandidates]; Assert.Equal(0, r.MinTargets); return [mine]; };

        game.Leave(defector, ZoneType.Graveyard);
        await game.ResolveAsync();
        game.Leave(parents, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal([mine], offered!);
        var role = Assert.Single(Roles(game));
        Assert.Same(mine, role.AttachedTo);
        Assert.Same(game.Alice, role.Controller);
        Assert.Same(game.Alice, role.Owner);
        var incubator = Assert.Single(Incubators(game));
        Assert.Same(game.Alice, incubator.Controller);
        Assert.Equal(3, incubator.Counters.Count(CounterType.PlusOnePlusOne));
    }

    /// <summary>CR 613.7, 704.5m: of two effects that set the base the later one counts, and the Role goes once its host is
    /// no creature any more.</summary>
    [Fact]
    public async Task CursedRole_OnAnAnimatedLand_TheLaterBaseCounts_AndItGoesAtEndOfTurn()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Forest");
        async Task FormAsync()
        {
            var form = game.Place(game.Alice, "Hydroform", ZoneType.Hand);
            game.AddMana(game.Alice, "GU");
            game.Script(game.Alice).QueueTargets([land]);
            Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(form, [])));
            await game.ResolveAsync();
            Assert.Equal((3, 3), (land.GetEffectivePower(), land.GetEffectiveToughness()));
        }

        await FormAsync();
        game.Script(game.Alice).QueueTargets([land]);
        game.Enter(game.Alice, "Spiteful Hexmage");
        await game.ResolveAsync();
        Assert.Same(land, Assert.Single(Roles(game)).AttachedTo);
        Assert.Equal((1, 1), (land.GetEffectivePower(), land.GetEffectiveToughness()));
        await FormAsync();

        using (game.Game.EnterScope()) game.Services.Effects.ExpireEndOfTurn();
        game.CheckStateBasedActions();
        Assert.False(land.IsEffectivelyCreature());
        Assert.Empty(Roles(game));
    }

    /// <summary>CR 301.7, 702.122: a Vehicle is a target only while it is crewed, and drops its Role afterwards.</summary>
    [Fact]
    public async Task MaraudingDreadship_IsATargetForARoleOnlyWhileCrewed()
    {
        using var game = new TestGame();
        var ship = (Permanent)game.Enter(game.Alice, "Marauding Dreadship");
        await game.ResolveAsync();
        Assert.Equal(2, Assert.Single(Incubators(game)).Counters.Count(CounterType.PlusOnePlusOne));
        game.Place(game.Alice, "Hill Giant");
        IReadOnlyList<object> offered = [];
        game.Script(game.Alice).OtherTargets = r => { offered = [.. r.LegalCandidates]; return [offered.Contains(ship) ? ship : offered[0]]; };
        game.Enter(game.Alice, "Redtooth Genealogist");
        await game.ResolveAsync();
        Assert.DoesNotContain(ship, offered);

        Assert.True(await game.ActivateAsync(game.Alice, ship.Abilities.OfType<IActivatedAbility>().Single()));
        await game.ResolveAsync();
        game.Enter(game.Alice, "Redtooth Genealogist");
        await game.ResolveAsync();
        Assert.Equal((5, 2), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));

        using (game.Game.EnterScope()) game.Services.Effects.ExpireEndOfTurn();
        game.CheckStateBasedActions();
        Assert.DoesNotContain(Roles(game), r => r.AttachedTo == ship);
    }

    /// <summary>CR 601.2c, 603.2c: one trigger for each spell cast that targets a creature, however many; a player, a card
    /// and a spell are no creature.</summary>
    [Theory]
    [InlineData("Shock", "R", "player", 0)]
    [InlineData("Shock", "R", "creature", 1)]
    [InlineData("Raise Dead", "B", "card", 0)]
    [InlineData("Allied Assault", "WWWW", "both", 1)]
    [InlineData("Pacifism", "WW", "creature", 1)]
    [InlineData("Curse of Opulence", "R", "player", 0)]
    [InlineData("Divination", "UUU", "none", 0)]
    public async Task TillerOfFlesh_CountsSpellsThatTargetACreature(string spell, string mana, string aim, int times)
    {
        using var game = new TestGame(carol: new(), dave: new());
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        game.Place(game.Alice, "Tiller of Flesh");
        var mine = game.Place(game.Alice, "Colossal Dreadmaw");
        var theirs = game.Place(game.Bob, "Colossal Dreadmaw");
        var dead = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        var card = game.Place(game.Alice, spell, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        if (aim != "none")
            game.Script(game.Alice).OtherTargets = _ => aim switch { "player" => [game.Bob], "card" => [dead], "both" => [mine, theirs], _ => [mine] };
        var actions = game.Record<KeywordActionEvent>();
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        Assert.Equal(times, Incubators(game).Count);
        Assert.Equal(times, actions.Count(a => a.Action == KeywordActionFamilies.Incubate));
    }

    /// <summary>CR 707.10: an opponent's spell and a spell aimed at a spell don't count, and a copy isn't cast.</summary>
    [Fact]
    public async Task TillerOfFlesh_AnOpponentsSpell_ACounterspellAndACopyDoNotCount()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Tiller of Flesh");
        var dreadmaw = game.Place(game.Alice, "Colossal Dreadmaw");
        var theirs = game.Place(game.Bob, "Giant Growth", ZoneType.Hand);
        var counter = game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "G");
        game.AddMana(game.Alice, "UU");
        game.Script(game.Bob).QueueTargets([dreadmaw]);
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(theirs, [])));
        game.Script(game.Alice).OtherTargets = r => [r.LegalCandidates[0]];
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(counter, [])));
        await game.ResolveAsync();
        Assert.Empty(Incubators(game));

        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        var twin = game.Place(game.Alice, "Twincast", ZoneType.Hand);
        game.AddMana(game.Alice, "GUU");
        game.Script(game.Alice).QueueTargets([dreadmaw]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(growth, [])));
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(twin, [])));
        await game.ResolveAsync();
        Assert.Single(Incubators(game));
    }

    /// <summary>"Another": each of two Spellcasters may only choose the other; both triggers resolve before the spell.</summary>
    [Fact]
    public async Task SplashySpellcasters_ChooseEachOther_BeforeTheSpellResolves()
    {
        using var game = new TestGame();
        var one = Stolen(game, game.Bob, game.Alice, "Splashy Spellcaster");
        var two = (Permanent)game.Place(game.Alice, "Splashy Spellcaster");
        game.Place(game.Bob, "Splashy Spellcaster");
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.Script(game.Alice).OtherTargets = r => [Assert.Single(r.LegalCandidates)];
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);
        game.AddMana(game.Alice, "UUU");
        var spellWas = new List<ZoneType>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(m => { if (m.Card.Name == "Sorcerer") spellWas.Add(spell.Zone); });
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        Assert.Equal([ZoneType.Stack, ZoneType.Stack], spellWas);
        Assert.Equal([one, two], Roles(game).Select(r => r.AttachedTo).OrderBy(host => host == two));
    }

    /// <summary>"It" is the creature that entered, and this permanent only where the event is its own.</summary>
    [Theory]
    [InlineData("When this creature enters", false)]
    [InlineData("Whenever another creature you control enters", true)]
    [InlineData("When this creature enters and whenever you draw your second card each turn", false)]
    public void ARoleAttachedToIt_NamesTheCreatureOfTheEvent(string head, bool other)
    {
        var frame = TriggerProductGame.TryFrame(head, "create a Cursed Role token attached to it");
        var host = Assert.IsType<EffectDef.CreateRole>(frame?.Effect).Host;
        Assert.Equal(other, host is Affected.TriggeringPermanent);
        Assert.Equal(!other, host is Affected.ThisObject);
    }

    // ── the bots ────────────────────────────────────────────────────────

    private static void Seat(TestGame game, bool client) => game.SetAgent(game.Alice,
        client ? BotSeat.Create(game.Alice, "Default", 3) : new HeuristicBotAgent());

    /// <summary>CR 604.3: the Cursed Role costs a creature the size its own ability gives it, not the printed 0/1. With
    /// six card types in graveyards Tarmogoyf is 6/7.</summary>
    [Theory]
    [InlineData("Memnite", "Memnite", false)]
    [InlineData("Memnite", "Memnite", true)]
    [InlineData("Hill Giant", "Spiteful Hexmage", false)]
    [InlineData("Hill Giant", "Spiteful Hexmage", true)]
    public async Task TheBot_DoesNotCurseACreatureThatCountsItsSize(string beside, string expected, bool client)
    {
        using var game = new TestGame();
        foreach (var name in new[] { "Memnite", "Shock", "Forest", "Divination", "Pacifism" })
            game.Place(game.Bob, name, ZoneType.Graveyard);
        var goyf = (Permanent)game.Place(game.Alice, "Tarmogoyf");
        Assert.Equal((6, 7), (goyf.GetEffectivePower(), goyf.GetEffectiveToughness()));
        game.Place(game.Alice, beside);
        Seat(game, client);
        game.Enter(game.Alice, "Spiteful Hexmage");
        await game.ResolveAsync();
        Assert.Equal(expected, Assert.Single(Roles(game)).AttachedTo!.Name);
    }

    /// <summary>CR 303.4i: the price is offered even when the Sage has left, and buys nothing then. A bot keeps its mana.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheBot_PaysForUnassumingSagesRoleOnlyWhileItIsThere(bool gone, bool client)
    {
        using var game = new TestGame();
        Permanent[] lands = [(Permanent)game.Place(game.Alice, "Plains"), (Permanent)game.Place(game.Alice, "Plains")];
        game.SetTurn(game.Alice);
        Seat(game, client);
        var sage = (Permanent)game.Enter(game.Alice, "Unassuming Sage");
        if (gone) game.Leave(sage, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(gone ? 0 : 1, Roles(game).Count);
        Assert.All(lands, land => Assert.Equal(!gone, land.IsTapped));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotTurnsOverOnlyAnIncubatorThatCanSurvive(bool client)
    {
        using var game = new TestGame();
        for (var i = 0; i < 3; i++)
        {
            game.Place(game.Alice, "Wastes");
            game.Place(game.Alice, "Wastes", ZoneType.Library);
        }
        var empty = Assert.Single(TokenFactory.CreatePredefined(PredefinedToken.Incubator, game.Alice, zones: game.Services.Zones));
        var stocked = Assert.Single(TokenFactory.CreatePredefined(PredefinedToken.Incubator, game.Alice, zones: game.Services.Zones,
            plusOneCounters: 3));
        Seat(game, client);

        await game.RunTurnAsync(game.Alice);

        Assert.False(empty.IsEffectivelyCreature());
        Assert.True(empty.IsPresentOnBattlefield);
        Assert.True(stocked.IsEffectivelyCreature());
        Assert.Equal(3, stocked.GetEffectivePower());
    }
}
