using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 727.1-3. The initiative taken by an effect and asked about by card abilities, in real
/// games of three seats.</summary>
public sealed class InitiativeReaderTests
{
    private static readonly string[] Library = ["Mountain", "Island", "Plains", "Swamp", "Forest"];

    // ── Take the initiative ─────────────────────────────────────────────

    [Fact]
    public async Task TheAbilitysControllerTakesItAndVenturesAlthoughItsSourceHasLeft()
    {
        using var table = new TestGame(carol: new());
        table.SetTurn(table.Alice);
        var sneak = new Creature("Sneak", "{3}{B}", 2, 2);
        sneak.AddAbility(new TriggeredAbility(sneak, table.Alice,
            Triggers.AfterZoneChange((e, a) => e.ToZone == ZoneType.Battlefield && e.Card == a.Source),
            effects: [TakeInitiativeEffect.ForController]));
        await table.EnterAsync(table.Alice, sneak);
        table.Leave(sneak, ZoneType.Graveyard);
        await table.ResolveAsync();

        // CR 113.7a — and the take ventures into Undercity (CR 727.2).
        Assert.Same(table.Alice, table.Game.Initiative);
        Assert.Equal("Undercity", table.Alice.Venture.Current?.Definition.Name);
    }

    [Fact]
    public async Task EachCopyOfASpellTakesItForItsOwnController()
    {
        using var table = Table();
        var takes = table.Record<InitiativeTakenEvent>();
        // CR 707.10 — a copy's controller is "you" for the copy.
        table.PushSpell(table.Alice, new Instant("Explore", "{4}{R}"), TakeInitiativeEffect.ForController);
        table.PushSpell(table.Carol, new Instant("Explore copy", "{4}{R}"), TakeInitiativeEffect.ForController);
        await table.ResolveAsync();

        Assert.Equal([table.Carol, table.Alice], takes.Select(t => t.Taker));
        Assert.Same(table.Alice, table.Game.Initiative);
    }

    // ── "If you have the initiative" ────────────────────────────────────

    /// <summary>CR 603.4 — the intervening if is checked as it would trigger and as it resolves; a
    /// branch in the instructions reads the game as it resolves (CR 608.2h).</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task AnEndStepInterveningIfIsCheckedTwice(bool heldAsTheStepBegins, bool lostInResponse)
    {
        using var table = Table();
        Assert.True(table.Game.TakeInitiative(heldAsTheStepBegins ? table.Alice : table.Bob));
        await table.ResolveAsync(); // the take's own venture (CR 727.2): there is no dungeon to enter
        var source = Permanent(table, table.Alice, "Caretaker");
        var endStep = new EventTriggerCondition<StepStartedEvent>((e, a) =>
            e.StepType == StepStateType.End && e.Player == a.Controller);
        var fired = 0;
        var branch = new List<bool>();
        table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(source, table.Alice, endStep,
            effects: [new Effect("Intervening if", () => fired++)],
            interveningIfFor: ability => InitiativeConditions.Holds(ability.Controller)));
        table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(source, table.Alice, endStep,
            effects: [Effect.WithContext("Branch", c => branch.Add(InitiativeConditions.Holds(c.Controller)))]));
        table.Script(table.Alice).QueuePriorityAt(StepStateType.End, context =>
        {
            Assert.Equal(heldAsTheStepBegins ? 2 : 1, context.Stack.Count);
            if (lostInResponse) Assert.True(table.Game.TakeInitiative(table.Carol));
            if (!heldAsTheStepBegins) Assert.True(table.Game.TakeInitiative(table.Alice));
            return PriorityAction.Pass;
        });

        await table.BeginStepAsync(StepStateType.End);

        Assert.Equal(heldAsTheStepBegins && !lostInResponse ? 1 : 0, fired);
        Assert.Equal(!lostInResponse, Assert.Single(branch));
    }

    // ── "Whenever you attack the player who has the initiative" ─────────

    [Theory]
    [InlineData("two at the holder", 1)]
    [InlineData("one at the holder, one elsewhere", 1)]
    [InlineData("another player", 0)]
    [InlineData("the holder's planeswalker", 0)]
    [InlineData("nobody holds it", 0)]
    public async Task AttackingTheHolderTriggersOnce(string attack, int expected)
    {
        using var table = Table();
        if (attack != "nobody holds it") Assert.True(table.Game.TakeInitiative(table.Bob));
        var first = Creature(table, table.Alice, "First");
        var second = Creature(table, table.Alice, "Second");
        object walker = table.Place(table.Bob, new Planeswalker("Defender", "{3}", startingLoyalty: 4));
        AttackerDeclaration[] declared = attack switch
        {
            "two at the holder" => [new(first, table.Bob), new(second, table.Bob)],
            "one at the holder, one elsewhere" => [new(first, table.Bob), new(second, table.Carol)],
            "another player" => [new(first, table.Carol)],
            "the holder's planeswalker" => [new(first, walker)],
            _ => [new(first, table.Bob)],
        };
        var disputes = 0;
        OnAttackingTheHolder(table, table.Alice, () => disputes++);
        // Another player's, watching the same declaration.
        var carols = 0;
        OnAttackingTheHolder(table, table.Carol, () => carols++);

        await AttackAsync(table, declared);

        Assert.Equal(expected, disputes);
        Assert.Equal(0, carols);
    }

    // ── The defending player, and "you or a player you're attacking" ────

    /// <summary>CR 508.5: a planeswalker's controller is the defending player, but is not a player
    /// being attacked (CR 508.6).</summary>
    [Theory]
    [InlineData("alice", "bob", true, false)]
    [InlineData("alice", "bob's planeswalker", true, false)]
    [InlineData("bob", "bob", true, true)]
    [InlineData("bob", "bob's planeswalker", false, true)]
    [InlineData("carol", "bob", false, false)]
    [InlineData("nobody", "bob", false, false)]
    public async Task TheAttackReadersFollowTheDeclaredAttacks(
        string holder, string attacked, bool youOrAttacked, bool defending)
    {
        using var table = Table();
        var walker = table.Place(table.Bob, new Planeswalker("Defender", "{3}", startingLoyalty: 4));
        var attacker = Creature(table, table.Alice, "Attacker");
        var held = holder switch
        {
            "alice" => table.Alice,
            "bob" => table.Bob,
            "carol" => table.Carol,
            _ => null,
        };
        if (held is not null) Assert.True(table.Game.TakeInitiative(held));
        (bool YouOrAttacked, bool Defending)? read = null;
        var source = Permanent(table, table.Alice, "Sweep");
        table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(source, table.Alice,
            YouAttack(), effects: [Effect.WithContext("Read", c => read =
                (InitiativeConditions.YouOrAPlayerYouAreAttackingHolds(c.Controller),
                    InitiativeConditions.DefendingPlayerHolds(attacker)))]));

        await AttackAsync(table, new AttackerDeclaration(attacker, attacked == "bob" ? table.Bob : walker));

        Assert.Equal((youOrAttacked, defending), read);
    }

    /// <summary>CR 603.4 — "you're attacking" is the present: with the attacker gone from combat as the
    /// ability resolves, nobody is being attacked.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task APlayerNoLongerBeingAttackedDoesNotCount(bool removedInResponse, int expected)
    {
        using var table = Table();
        Assert.True(table.Game.TakeInitiative(table.Bob));
        var attacker = Creature(table, table.Alice, "Attacker");
        var source = Permanent(table, table.Alice, "Sweep");
        var swept = 0;
        table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(source, table.Alice, YouAttack(),
            effects: [new Effect("Sweep", () => swept++)],
            interveningIfFor: a => InitiativeConditions.YouOrAPlayerYouAreAttackingHolds(a.Controller)));
        table.Script(table.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            if (removedInResponse) attacker.RemoveFromCombat();
            return PriorityAction.Pass;
        });

        await AttackAsync(table, new AttackerDeclaration(attacker, table.Bob));

        Assert.Equal(expected, swept);
    }

    /// <summary>CR 508.4: a creature put onto the battlefield attacking was never declared, and its
    /// controller is attacking that player all the same.</summary>
    [Fact]
    public void ACreaturePutAttackingTheHolderMakesThemAPlayerYouAreAttacking()
    {
        using var table = Table();
        Assert.True(table.Game.TakeInitiative(table.Bob));
        Assert.False(InitiativeConditions.YouOrAPlayerYouAreAttackingHolds(table.Alice));

        LiveAttack.Begin(table.Alice)
            .PutAttacking(Creature(table, table.Alice, "Token"), AttackTarget.Player(table.Bob));

        Assert.True(InitiativeConditions.YouOrAPlayerYouAreAttackingHolds(table.Alice));
        // Only the attacking player is attacking anyone.
        Assert.False(InitiativeConditions.YouOrAPlayerYouAreAttackingHolds(table.Carol));
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    // Three seats with no dungeon to enter: these tests are of the readers.
    private static TestGame Table()
    {
        var table = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));
        foreach (var player in table.Players) player.Venture.SetOutsideTheGame([]);
        table.SetTurn(table.Alice);
        return table;
    }

    private static Creature Creature(TestGame table, Player controller, string name) =>
        table.Place(controller, new Creature(name, "{1}", 2, 2));

    private static Enchantment Permanent(TestGame table, Player controller, string name) =>
        table.Place(controller, new Enchantment(name, "{2}"));

    private static ITriggerCondition YouAttack() => new EventTriggerCondition<AttackersDeclaredEvent>(
        (e, a) => ReferenceEquals(e.Combat.AttackingPlayer, a.Controller));

    private static void OnAttackingTheHolder(TestGame table, Player controller, Action act) =>
        table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(
            Permanent(table, controller, $"{controller.Name}'s Dispute"), controller,
            new AttackTheInitiativeHolderCondition(), effects: [new Effect("Dispute", act)]));

    private static async Task AttackAsync(TestGame table, params AttackerDeclaration[] attackers)
    {
        table.Script(table.Alice).QueueAttackers(new CombatPlan(attackers));
        await table.RunTurnAsync(table.Alice);
    }
}
