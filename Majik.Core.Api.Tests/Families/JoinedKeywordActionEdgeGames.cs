using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.Core.Api.Tests.WholeCards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The edges of a keyword action beside another instruction, and of the abilities that watch one: the order of
/// the steps, a target or a source that has left, a change of control, and what the bots do with nothing to choose.</summary>
[OwnCardRows("each row is another edge of a joined keyword action: order, lost targets, departed sources or an empty choice")]
public sealed class JoinedKeywordActionEdgeGames
{
    private static TestGame Four() => new(carol: new(), dave: new(), playersGame: true);
    private static int Plus(Permanent c) => c.Counters.Count(CounterType.PlusOnePlusOne);
    private static int Minus(Permanent c) => c.Counters.Count(CounterType.MinusOneMinusOne);
    private static Permanent P(TestGame g, Player p, string n) => (Permanent)g.Place(p, n);
    private static List<Permanent> Tokens(Player p) => p.Zones.Battlefield.CardsView.OfType<Permanent>().Where(x => x.IsToken).ToList();
    private static int Count(IEnumerable<KeywordActionEvent> e, string a) => e.Count(x => x.Action == a);

    private static async Task Cast(TestGame g, Player p, string name, string mana, params object[] targets)
    {
        var c = g.Place(p, name, ZoneType.Hand);
        g.AddMana(p, mana);
        Assert.True(await g.CastAsync(p, c, targets), name + ": " + string.Join("; ", g.Script(p).ActionsReversed));
    }

    private static async Task Do(TestGame g, Player p, EffectDef effect)
    {
        var def = CardDefinition.Artifact("Doer", "{0}").WithAbility(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.TapSelf()), default, effect, TimingDef.AnyTime)).Build();
        var s = (Permanent)g.Place(p, DefinitionBuild.Build(def, p));
        Assert.True(await g.ActivateAsync(p, Assert.Single(s.Abilities.OfType<IActivatedAbility>())));
    }

    private static EffectDef Surveil(int n) => new EffectDef.LibraryLook(LibraryOperation.Surveil, QuantityDef.Of(n));
    private static EffectDef Scry(int n) => new EffectDef.LibraryLook(LibraryOperation.Scry, QuantityDef.Of(n));

    [Fact]
    public async Task StolenSpybugAnswersItsControllerOnly()
    {
        using var g = Four();
        var (you, foe) = (g.Alice, g.Players[2]);
        var bug = P(g, foe, "Dimir Spybug");
        bug.ChangeController(you);
        var second = P(g, you, "Dimir Spybug");
        await Do(g, foe, Surveil(2)); await g.ResolveAsync();
        Assert.Equal((0, 0), (Plus(bug), Plus(second)));
        await Do(g, you, Surveil(2)); await g.ResolveAsync();
        Assert.Equal((1, 1), (Plus(bug), Plus(second)));
        await Do(g, you, Scry(2)); await g.ResolveAsync();
        Assert.Equal((1, 1), (Plus(bug), Plus(second)));
    }

    [Theory]
    [InlineData("Grizzly Bears", 2, true)]
    [InlineData("Memnite", 2, true)]
    [InlineData("Hill Giant", 2, false)]
    public async Task GrimAfflictionProliferatesOnTheDyingCreature(string name, int minus, bool dies)
    {
        using var g = Four();
        var foe = g.Players[3];
        var t = P(g, foe, name);
        var atEvent = new List<(ZoneType, int)>();
        g.Services.EventBus.Subscribe<KeywordActionEvent>(_ => atEvent.Add((t.Zone, Minus(t))));
        g.Script(g.Alice).QueueChoice(o => { Assert.Contains(t, o); return [t]; });
        await Cast(g, g.Alice, "Grim Affliction", "2B", t);
        await g.ResolveAsync();
        Assert.Equal([(ZoneType.Battlefield, minus)], atEvent);
        Assert.Equal(dies ? ZoneType.Graveyard : ZoneType.Battlefield, t.Zone);
    }

    [Theory]
    [InlineData("Fuel for the Cause", "2UU", "proliferate", 1)]
    [InlineData("Confirm Suspicions", "3UU", "investigate", 3)]
    public async Task TheSecondStepStaysWhenTheSpellCantBeCountered(string name, string mana, string action, int n)
    {
        using var g = Four();
        var foe = g.Players[1];
        g.SetTurn(foe);
        await Cast(g, foe, "Carnage Tyrant", "4GG");
        var spell = Assert.Single(g.Services.Stack.GetAll());
        var ev = g.Record<KeywordActionEvent>();
        await Cast(g, g.Alice, name, mana, spell);
        await g.ResolveAsync();
        Assert.Equal(n, Count(ev, action));
        Assert.Contains(foe.Zones.Battlefield.CardsView, c => c.Name == "Carnage Tyrant");
        Assert.Equal(n == 3 ? 3 : 0, Tokens(g.Alice).Count);
    }

    [Theory]
    [InlineData("Trostani's Judgment", "5W", "populate")]
    [InlineData("Spread the Sickness", "4B", "proliferate")]
    [InlineData("Whisper of the Dross", "B", "proliferate")]
    [InlineData("Volt Charge", "2R", "proliferate")]
    [InlineData("Drown in Ichor", "1B", "proliferate")]
    [InlineData("Wanderer's Strike", "4W", "proliferate")]
    [InlineData("Atomize", "2BG", "proliferate")]
    [InlineData("Bleeding Edge", "1BB", "amass")]
    public async Task ALostSoleTargetStopsBothSteps(string name, string mana, string action)
    {
        for (var left = 0; left < 2; left++)
        {
            using var g = Four();
            var foe = g.Players[2];
            var t = P(g, foe, "Grizzly Bears");
            var ev = g.Record<KeywordActionEvent>();
            await Cast(g, g.Alice, name, mana, t);
            if (left == 1) g.Leave(t, ZoneType.Hand);
            await g.ResolveAsync();
            Assert.Equal(1 - left, Count(ev, action));
            if (left == 0 && name != "Whisper of the Dross") Assert.NotEqual(ZoneType.Battlefield, t.Zone);
        }
    }

    [Fact]
    public async Task BleedingEdgeWithNoTargetStillAmasses()
    {
        using var g = Four();
        g.Script(g.Alice).QueueTargets([]);
        await Cast(g, g.Alice, "Bleeding Edge", "1BB");
        await g.ResolveAsync();
        var army = Assert.Single(Tokens(g.Alice));
        Assert.Equal(2, Plus(army));
        Assert.True(army.HasSubtype(CardSubtype.Zombie));
    }

    [Fact]
    public async Task SpreadOnAnIndestructibleCreatureStillProliferates()
    {
        using var g = Four();
        var t = P(g, g.Players[1], "Darksteel Myr");
        var ev = g.Record<KeywordActionEvent>();
        await Cast(g, g.Alice, "Spread the Sickness", "4B", t);
        await g.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, t.Zone);
        Assert.Equal(1, Count(ev, "proliferate"));
    }

    [Fact]
    public async Task RootbornTokenIsIndestructibleTooAndALaterCreatureIsNot()
    {
        using var g = Four();
        var you = g.Alice;
        await Cast(g, you, "Eyes in the Skies", "3W");
        await g.ResolveAsync();
        Assert.Equal(2, Tokens(you).Count);
        Assert.All(Tokens(you), x => Assert.True(x.HasEffectiveKeyword("Flying")));
        await Cast(g, you, "Rootborn Defenses", "2W");
        await g.ResolveAsync();
        Assert.Equal(3, Tokens(you).Count);
        Assert.All(Tokens(you), x => Assert.True(x.HasEffectiveKeyword("Indestructible")));
        var late = (Permanent)g.Enter(you, "Grizzly Bears");
        Assert.False(late.HasEffectiveKeyword("Indestructible"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PopulateDoublesAndDoesNothingWithoutAToken(bool token)
    {
        using var g = Four();
        var you = g.Alice;
        P(g, you, "Parallel Lives");
        P(g, you, "Grizzly Bears");
        await Cast(g, you, token ? "Horncaller's Chant" : "Rootborn Defenses", token ? "7G" : "2W");
        await g.ResolveAsync();
        Assert.Equal(token ? 4 : 0, Tokens(you).Count);
    }

    [Fact]
    public async Task RadstormStormCopiesProliferateEachAnew()
    {
        using var g = Four();
        var (you, foe) = (g.Alice, g.Players[3]);
        foe.AddPoisonCounters(1);
        P(g, foe, "Grizzly Bears");
        await Cast(g, you, "Memnite", "1"); await g.ResolveAsync();
        await Cast(g, you, "Memnite", "1"); await g.ResolveAsync();
        for (var i = 0; i < 3; i++) g.Script(you).QueueChoice(o => [foe]);
        await Cast(g, you, "Radstorm", "3U");
        var ev = g.Record<KeywordActionEvent>();
        await g.ResolveAsync();
        Assert.Equal(3, Count(ev, "proliferate"));
        Assert.Equal(4, foe.PoisonCounters);
    }

    [Fact]
    public async Task NotionRainDealsItsDamageOnceFromTheSpell()
    {
        using var g = Four();
        var you = g.Alice;
        for (var i = 0; i < 6; i++) g.Place(you, "Island", ZoneType.Library);
        var bug = P(g, you, "Dimir Spybug");
        var dmg = g.Record<DamageDealtEvent>();
        var life = you.LifeTotal;
        await Cast(g, you, "Notion Rain", "1UB");
        await g.ResolveAsync();
        Assert.Equal(life - 2, you.LifeTotal);
        Assert.Single(dmg);
        Assert.Equal(2, you.Zones.Hand.Count);
        Assert.Equal(1, Plus(bug));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task UnstableExperimentDoesTheStepWhoseTargetIsLeft(int mode)
    {
        using var g = Four();
        var (you, other) = (g.Alice, g.Players[2]);
        var bear = P(g, you, "Grizzly Bears");
        var ultron = P(g, you, "Iron Monger, Sadistic Tycoon");
        g.Place(you, "Island", ZoneType.Library);
        g.Place(other, "Island", ZoneType.Library);
        await Cast(g, you, "Unstable Experiment", "1U", other, bear);
        if (mode == 1) g.Leave(bear, ZoneType.Graveyard);
        if (mode == 2) { var gone = g.Game.ConcedeWhenNextChecked(other); }
        var ev = g.Record<KeywordActionEvent>();
        await g.ResolveAsync();
        Assert.Equal(mode == 1 ? 0 : 1, Count(ev, "connive"));
        Assert.Equal(mode == 1 ? 0 : 1, Plus(ultron));
        if (mode != 2) Assert.Single(other.Zones.Hand.CardsView);
        Assert.Equal(0, Plus(bear));
        Assert.Equal(mode == 1 ? 1 : 0, you.Zones.Library.Count);
    }

    [Theory]
    [InlineData("pay", 1)]
    [InlineData("damage", 1)]
    [InlineData("both", 1)]
    [InlineData("gainlose-other", 0)]
    [InlineData("late", 0)]
    public async Task SoothsayerReadsPaidLifeAndDamage(string how, int surveils)
    {
        using var g = Four();
        var you = g.Alice;
        P(g, you, "Starlit Soothsayer");
        if (how == "pay") { using var s = g.Game.EnterScope(); Majik.Core.Primitives.Fx.PayLife(you, 2, g.Services.EventBus); }
        if (how == "damage")
        {
            g.SetTurn(g.Players[1]);
            await Cast(g, g.Players[1], "Lightning Bolt", "R", you); await g.ResolveAsync();
        }
        if (how == "both") { you.GainLife(1); you.LoseLife(1); }
        if (how == "gainlose-other") { g.Players[1].GainLife(1); g.Players[2].LoseLife(1); }
        g.SetTurn(you);
        var ev = g.Record<SurveilEvent>();
        await g.BeginStepAsync(StepStateType.End);
        if (how == "late") { you.GainLife(1); await g.ResolveAsync(); }
        Assert.Equal(surveils, ev.Count);
        await g.BeginStepAsync(StepStateType.End);
    }

    [Theory]
    [InlineData("before", 1)]
    [InlineData("countered", 1)]
    [InlineData("creature", 0)]
    [InlineData("land", 0)]
    [InlineData("foe", 0)]
    public async Task HerbieCountsNoncreatureCasts(string how, int surveils)
    {
        using var g = Four();
        var (you, foe) = (g.Alice, g.Players[1]);
        var target = P(g, foe, "Hill Giant");
        if (how is "before" or "countered") await Cast(g, you, "Whisper of the Dross", "B", target);
        if (how == "countered") await Cast(g, foe, "Counterspell", "UU", g.Services.Stack.GetAll().First());
        if (how == "creature") await Cast(g, you, "Grizzly Bears", "1G");
        if (how == "land") await g.ActAsync(you, new PriorityAction.PlayLand(g.Place(you, "Island", ZoneType.Hand)));
        if (how == "foe") await Cast(g, foe, "Whisper of the Dross", "B", target);
        await g.ResolveAsync();
        P(g, you, "H.E.R.B.I.E., Lovable Robot");
        var ev = g.Record<SurveilEvent>();
        await g.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Equal(surveils, ev.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CopyCatchersCopiesItselfAfterItLeft(bool pays)
    {
        using var g = Four();
        var you = g.Alice;
        var c = P(g, you, "Copy Catchers");
        g.Place(you, "Island", ZoneType.Library);
        P(g, you, "Island"); P(g, you, "Island");
        var once = false;
        g.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (once || e.StackObject is not TriggeredAbility a || a.Source != c) return;
            once = true;
            g.Leave(c, ZoneType.Graveyard);
        });
        g.Script(you).QueueYesNo(pays);
        await Do(g, you, Surveil(1));
        await g.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, c.Zone);
        Assert.True(once);
        Assert.Equal(pays ? 1 : 0, Tokens(you).Count(t => t.Name == "Copy Catchers"));
    }

    [Fact]
    public async Task ChupacabraWithoutATargetAndWalkerInTheSameGame()
    {
        using var g = Four();
        var you = g.Alice;
        P(g, you, "Lurking Chupacabra");
        var walker = P(g, you, "Wildgrowth Walker");
        var diver = P(g, you, "Merfolk Cave-Diver");
        var caravel = P(g, you, "Shadowed Caravel");
        g.Place(you, "Island", ZoneType.Library);
        var life = you.LifeTotal;
        g.Enter(you, "Cenote Scout");
        await g.ResolveAsync();
        Assert.Equal((1, life + 3, 1), (Plus(walker), you.LifeTotal, Plus(caravel)));
        Assert.Equal(3, diver.GetEffectivePower());
        var foe = g.Players[2];
        var bear = P(g, foe, "Grizzly Bears");
        // Each explore of one creature is its own event (CR 701.44).
        var ranger = g.Enter(you, "Jadelight Ranger");
        g.Script(you).QueueTargets([bear]); g.Script(you).QueueTargets([bear]);
        await g.ResolveAsync();
        Assert.Equal(3, Plus(walker));
        Assert.Equal(life + 9, you.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UltronThatDiedStillConnivesForTheOtherWatcher(bool stays)
    {
        using var g = Four();
        var (you, foe) = (g.Alice, g.Players[1]);
        var ultron = P(g, you, "Ultron, Unlimited");
        var monger = P(g, you, "Iron Monger, Sadistic Tycoon");
        ultron.ClearSummoningSickness();
        g.Place(you, "Grizzly Bears", ZoneType.Library); g.Place(you, "Grizzly Bears", ZoneType.Library); g.Place(you, "Island", ZoneType.Library);
        P(g, you, "Island"); P(g, you, "Island");
        g.Script(you).QueueAttackers(new CombatPlan([new(ultron, foe)]));
        g.Script(you).QueueYesNo(true);
        var ev = g.Record<KeywordActionEvent>();
        if (!stays)
            g.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
            {
                if (e.StackObject is TriggeredAbility a && a.Source == ultron && ultron.Zone == ZoneType.Battlefield)
                    g.Leave(ultron, ZoneType.Graveyard);
            });
        await g.RunTurnAsync(you);
        Assert.Equal(1, Count(ev, "connive"));
        Assert.Equal(1, Plus(monger));
        Assert.Equal(stays ? 1 : 0, Tokens(you).Count);
        Assert.Equal(stays ? 2 : 0, Plus(ultron));
    }

    [Fact]
    public async Task ProftThatLeftStillPaysAndDraws()
    {
        using var g = Four();
        var you = g.Alice;
        var proft = P(g, you, "Proft, Consulting Detective");
        P(g, you, "Island"); P(g, you, "Island");
        g.Place(you, "Island", ZoneType.Library);
        g.Script(you).QueueYesNo(true);
        g.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility a && a.Source == proft && proft.Zone == ZoneType.Battlefield) g.Leave(proft, ZoneType.Exile);
        });
        await Do(g, you, Scry(1)); await g.ResolveAsync();
        Assert.Single(you.Zones.Hand.CardsView);
        Assert.Equal(0, Plus(proft));
    }

    [Fact]
    public async Task VoltChargeOnAPlaneswalkerDamagesFirst()
    {
        using var g = Four();
        var foe = g.Players[1];
        var pw = (Permanent)g.Enter(foe, "Jace Beleren");
        await g.ResolveAsync();
        Assert.Equal(3, pw.Counters.Count(CounterType.Loyalty));
        var offered = -1;
        await Cast(g, g.Alice, "Volt Charge", "2R", pw);
        var ev = g.Record<KeywordActionEvent>();
        g.Services.EventBus.Subscribe<KeywordActionEvent>(_ => offered = pw.Counters.Count(CounterType.Loyalty));
        await g.ResolveAsync();
        Assert.Equal(0, offered);
        Assert.Equal(ZoneType.Graveyard, pw.Zone);
    }

    [Fact]
    public async Task TheyWentThisWayInvestigatesWithNoBasicLeft()
    {
        using var g = Four();
        var you = g.Alice;
        g.Place(you, "Grizzly Bears", ZoneType.Library);
        await Cast(g, you, "They Went This Way", "2G");
        await g.ResolveAsync();
        Assert.Equal("Clue Token", Assert.Single(Tokens(you)).Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GambitPaysItsPhyrexianManaEitherWay(bool life)
    {
        using var g = Four();
        var you = g.Alice;
        g.Place(you, "Island", ZoneType.Library); g.Place(you, "Island", ZoneType.Library); g.Place(you, "Island", ZoneType.Library);
        var start = you.LifeTotal;
        await Cast(g, you, "Tezzeret's Gambit", life ? "3" : "3U");
        await g.ResolveAsync();
        Assert.Equal(start - (life ? 2 : 0), you.LifeTotal);
        Assert.Equal(2, you.Zones.Hand.Count);
    }

    private static IPlayerAgent Bot(Player p, bool client, int seed) =>
        client ? BotSeat.Create(p, "Default", seed, "heuristic") : new HeuristicBotAgent();

    [Theory]
    [InlineData("Radstorm", "3U", false, false, false)]
    [InlineData("Radstorm", "3U", false, true, false)]
    [InlineData("Radstorm", "3U", true, false, true)]
    [InlineData("Radstorm", "3U", true, true, true)]
    [InlineData("Rootborn Defenses", "2W", false, false, false)]
    [InlineData("Rootborn Defenses", "2W", false, true, false)]
    [InlineData("Vivisurgeon's Insight", "3UU", false, false, true)]
    [InlineData("Vivisurgeon's Insight", "3UU", false, true, true)]
    [InlineData("Eyes in the Skies", "3W", false, false, true)]
    [InlineData("Eyes in the Skies", "3W", false, true, true)]
    [InlineData("Courage in Crisis", "2G", false, false, true)]
    [InlineData("Courage in Crisis", "2G", false, true, true)]
    [InlineData("Grim Affliction", "2B", false, false, true)]
    [InlineData("Grim Affliction", "2B", false, true, true)]
    public async Task BotsCastOrHold(string name, string mana, bool poison, bool client, bool casts)
    {
        using var g = Four();
        var you = g.Alice;
        for (var i = 0; i < 9; i++) g.Place(you, "Forest", ZoneType.Library);
        if (poison) foreach (var o in g.Players.Skip(1)) o.AddPoisonCounters(1);
        if (name is "Courage in Crisis") P(g, you, "Grizzly Bears");
        if (name is "Grim Affliction") P(g, g.Players[1], "Memnite");
        var spell = g.Place(you, name, ZoneType.Hand);
        g.SetTurn(you);
        g.AddMana(you, mana);
        var act = await Bot(you, client, 5).ChoosePriorityActionAsync(g.Context(you));
        Assert.True(casts == (act is PriorityAction.CastSpell c && ReferenceEquals(c.Card, spell)), $"{name}: {act}");
    }

    [Theory]
    [InlineData("Night's Whisper", 20, 8)]
    [InlineData("Read the Bones", 20, 8)]
    [InlineData("Pointed Discussion", 20, 8)]
    [InlineData("Funeral Rites", 20, 8)]
    [InlineData("Ambition's Cost", 20, 8)]
    [InlineData("Infernal Contract", 20, 8)]
    [InlineData("Notion Rain", 20, 8)]
    [InlineData("Night's Whisper", 20, 3)]
    [InlineData("Read the Bones", 20, 3)]
    public async Task NoSelfCostSpellIsHeldAtTwentyLife(string name, int life, int library)
    {
        foreach (var client in new[] { false, true })
        {
            using var g = Four();
            var you = g.Alice;
            for (var i = 0; i < library; i++) g.Place(you, "Forest", ZoneType.Library);
            you.LifeTotal = life;
            var spell = g.Place(you, name, ZoneType.Hand);
            g.SetTurn(you);
            g.AddMana(you, "4BBBUU");
            var act = await Bot(you, client, 5).ChoosePriorityActionAsync(g.Context(you));
            Assert.True(act is PriorityAction.CastSpell c && ReferenceEquals(c.Card, spell), $"{name} {client}: {act}");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotProliferatesTheRightSide(bool client)
    {
        using var g = Four();
        var (you, foe) = (g.Alice, g.Players[2]);
        g.SetAgent(you, Bot(you, client, 5));
        var mine = P(g, you, "Grizzly Bears"); mine.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var weak = P(g, you, "Hill Giant"); weak.Counters.Add(CounterType.MinusOneMinusOne, 1);
        var theirs = P(g, foe, "Hill Giant"); theirs.Counters.Add(CounterType.MinusOneMinusOne, 1);
        var big = P(g, foe, "Grizzly Bears"); big.Counters.Add(CounterType.PlusOnePlusOne, 1);
        foe.AddPoisonCounters(2);
        var pw = (Permanent)g.Enter(you, "Jace Beleren");
        await Cast(g, you, "Radstorm", "3U"); await g.ResolveAsync();
        Assert.Equal((2, 1, 2, 1, 3), (Plus(mine), Minus(weak), Minus(theirs), Plus(big), foe.PoisonCounters));
    }
}
