using Majik.Core.Keywords;
using Majik.Core.Rules;
using Majik.Core.Costs;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(ForbidAttackActivationFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed partial class ProtectedAttackPairsInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private const string SpellFamily = "line.spell-instruction";
    private const string SpellRow = "forbid-attack";
    private const string Shield = "Until your next turn, creatures can't attack you.";

    [Fact]
    [ProvesFamily(SpellFamily, Scenario.Baseline, Partition = SpellRow)]
    [ProvesFamily(SpellFamily, Scenario.ThreeSeats, Partition = SpellRow)]
    public async Task AResolvedShieldProtectsOnlyItsCasterFromALaterHasteCreature()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var row = new CardEntity
        {
            Name = "Attack Shield Fixture",
            Layout = "normal",
            TypeLine = "Instant",
            ManaCost = "{W}",
            Cmc = 1,
            Colors = "[\"W\"]",
            OracleText = Shield,
        };
        var generated = DefinitionGenerator.Generate(row);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        var definition = generated.Card!.Definition;
        var spell = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        var walker = (Permanent)game.Place(game.Alice, "Jace Beleren");
        game.Script(game.Carol).QueueChoice(_ => [game.Alice]);
        var battle = (Permanent)await game.EnterAsync(game.Carol, "Invasion of Gobakhan // Lightshield Array");
        Assert.Equal(game.Alice.Id, battle.BattleProtectorId);
        await game.ResolveAsync();
        var attacker = (Permanent)await game.EnterAsync(game.Bob, "Raging Goblin");
        var request = Request(game.Bob);
        Assert.DoesNotContain(game.Alice, request.DefendersFor(attacker));
        Assert.Contains(walker, request.DefendersFor(attacker));
        Assert.Contains(battle, request.DefendersFor(attacker));
        Assert.Contains(game.Carol, request.DefendersFor(attacker));
        Assert.Contains("508.1c", request.Check(new CombatPlan([new(attacker, game.Alice)])));
        Assert.Null(request.Check(new CombatPlan([new(attacker, walker)])));
    }
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task GoadAndRepairObeyTheRestriction(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        Assert.True(game.Game.Goad(game.Alice, attacker));
        await CastShield(game, game.Alice, Shield);
        var request = Request(game.Bob);
        Assert.Equal(seats > 2, request.Eligible.Contains(attacker));
        Assert.Equal(seats > 2, request.MustAttack.Contains(attacker));
        var repaired = request.Repair(CombatPlan.None);
        Assert.Null(request.Check(repaired));
        Assert.Equal(seats > 2, repaired.Attackers.Count > 0);
        Assert.DoesNotContain(repaired.Attackers, attack => attack.DefendingPlayerOrPlaneswalker == game.Alice);

        game.Services.Effects.BeginTurn(game.Bob, 2);
        Assert.NotNull(game.Services.Effects.ForbiddenAttack(attacker, game.Alice));
        game.Services.Effects.BeginTurn(game.Alice, 3);
        Assert.Null(game.Services.Effects.ForbiddenAttack(attacker, game.Alice));
    }

    [Fact]
    [ProvesFamily(SpellFamily, Scenario.ControlChange, Partition = SpellRow)]
    [ProvesFamily(SpellFamily, Scenario.Copy, Partition = SpellRow)]
    public async Task EachCopyProtectsTheSeatThatResolvedIt()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var card = (Card)game.Place(game.Bob,
            DefinitionBuild.Build(Definition("Attack Shield Fixture", "Instant", Shield), game.Bob), ZoneType.Exile);
        ExilePlayPermission.Grant(card, game.Alice, PermittedCastPrice.ItsManaCost);
        game.AddMana(game.Alice, "W");
        var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, 1).Single(w => w.Card == card);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: way.Cost)));
        await ScenarioKit.CopyAndResolve(game, game.Carol, []);
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Assert.NotNull(game.Services.Effects.ForbiddenAttack(attacker, game.Alice));
        Assert.NotNull(game.Services.Effects.ForbiddenAttack(attacker, game.Carol));
        Assert.Null(game.Services.Effects.ForbiddenAttack(attacker, game.Players[3]));
    }

    [Fact]
    [ProvesFamily(SpellFamily, Scenario.LastKnownInformation, Partition = SpellRow)]
    [ProvesFamily(SpellFamily, Scenario.Replacement, Partition = SpellRow)]
    public async Task AShieldRemainsAfterItsSpellIsExiledAndIsCarriedIntoAFork()
    {
        using var game = new TestGame(carol: new());
        await ScenarioKit.PutReplacement(game, game.Carol, ScenarioKit.GraveyardReplacement);
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = await CastShield(game, game.Alice, Shield);
        Assert.Equal(ZoneType.Exile, spell.Zone);
        var fork = SandboxGame.From(game.Players, new GameRandom(37), _ => new DeterministicBotAgent(),
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var copy = (Permanent)fork.State.CardMap[attacker.InstanceId];
        var forkAlice = fork.State.PlayerFor(game.Alice);
        Assert.NotNull(fork.Game.Services.Effects.ForbiddenAttack(copy, forkAlice));
        fork.Game.Services.Effects.BeginTurn(forkAlice, 3);
        Assert.Null(fork.Game.Services.Effects.ForbiddenAttack(copy, forkAlice));
        Assert.NotNull(game.Services.Effects.ForbiddenAttack(attacker, game.Alice));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheCounterDurationEndsPermanently(bool phase)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Bob, "Hill Giant");
        var walker = (Permanent)game.Place(game.Alice, "Jace Beleren");
        const string words = "Target creature can't attack you or planeswalkers you control for as long as it has a vow counter on it.";
        var counter = new CounterType("Vow");
        await CastShield(game, game.Alice, words, attacker);
        Assert.Null(game.Services.Effects.ForbiddenAttack(attacker, game.Alice));
        attacker.Counters.Add(counter, 2);
        Assert.Null(game.Services.Effects.ForbiddenAttack(attacker, game.Alice));

        await CastShield(game, game.Alice, words, attacker);
        Assert.NotNull(game.Services.Effects.ForbiddenAttack(attacker, walker));
        Assert.Null(game.Services.Effects.ForbiddenAttack(other, game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(walker, game.Carol));
        Assert.Null(game.Services.Effects.ForbiddenAttack(attacker, walker));
        game.Services.Effects.Register(ControlEffects.Gain(attacker, game.Carol));
        Assert.NotNull(game.Services.Effects.ForbiddenAttack(attacker, game.Alice));

        attacker.Counters.Remove(counter);
        Assert.NotNull(game.Services.Effects.ForbiddenAttack(attacker, game.Alice));
        if (phase)
        {
            attacker.ClearSummoningSickness();
            Assert.Contains(attacker, Request(game.Carol).Eligible);
            var phaseSpell = game.Place(game.Alice, "Slip Out the Back", ZoneType.Hand);
            game.AddMana(game.Alice, "U");
            Assert.True(await game.CastAsync(game.Alice, phaseSpell, attacker));
            await game.ResolveAsync();
            Assert.True(attacker.IsPhasedOut);
            Assert.Equal(1, attacker.Counters.Count(counter));
            Assert.DoesNotContain(attacker, Request(game.Carol).Eligible);
            Assert.Null(game.Services.Effects.ForbiddenAttack(attacker, game.Alice));
            PhaseGroups.Apply([], [attacker]);
        }
        else
        {
            attacker.Counters.Remove(counter);
            attacker.Counters.Add(counter);
        }
        Assert.Null(game.Services.Effects.ForbiddenAttack(attacker, game.Alice));
    }

    [Fact]
    public async Task TheActivationUsesItsResolvingControllerAfterTheSourceLeaves()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, DefinitionBuild.Build(Definition("Shield Adept", "Creature — Human Wizard",
            "{W}: Until your next turn, creatures can't attack you."), game.Alice), ZoneType.Battlefield);
        var creature = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "W");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.NotNull(game.Services.Effects.ForbiddenAttack(creature, game.Alice));
    }

    private static CardDefinition Definition(string name, string type, string words)
    {
        var generated = DefinitionGenerator.Generate(new CardEntity
        {
            Name = name, TypeLine = type, Layout = "normal", ManaCost = "{W}", Cmc = 1,
            Colors = "[\"W\"]", Power = type.StartsWith("Creature", StringComparison.Ordinal) ? "2" : null,
            Toughness = type.StartsWith("Creature", StringComparison.Ordinal) ? "2" : null,
            OracleText = words,
        });
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        return generated.Card!.Definition;
    }

    private static Card PutShield(TestGame game, Player owner, string words) => (Card)game.Place(owner,
        DefinitionBuild.Build(Definition("Attack Shield Fixture", "Instant", words), owner), ZoneType.Hand);

    private static async Task<Card> CastShield(TestGame game, Player caster, string words, params object[] targets)
    {
        var spell = PutShield(game, caster, words);
        game.AddMana(caster, "W");
        Assert.True(await game.CastAsync(caster, spell, targets));
        await game.ResolveAsync();
        return spell;
    }

    private static AttackRequest Request(Player attacker)
    {
        var table = attacker.Game!;
        var effects = table.Services.Effects;
        return new(attacker, CombatDeclarationRules.EligibleAttackers(attacker, table.Players, effects), table.Players,
            effects, table.Services.AttackRestrictions);
    }
}
