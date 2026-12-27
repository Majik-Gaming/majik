using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticGoadInAGameTests(ITestOutputHelper output)
{
    private const string AuraWords = "Enchanted creature gets +2/+2 and is goaded.";
    private const string TribbleWords = "All Tribbles get +1/+0 and are goaded.";

    [Theory]
    [InlineData("Shiny Impetus", 2)]
    [InlineData("Koloth, Tribble Hunter", 2)]
    public void TheStaticLineHasAWholeLineReader(string name, int number)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(card).Single(line => line.Number == number);
        var family = new StaticGoadFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        Assert.Equal(line.RecordText, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading)));
        Assert.Single(family.Define(reading)!.Value);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheAurasOneAbilityFollowsItsAttachmentAndCurrentController(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var first = Ready(game, game.Bob);
        var second = Ready(game, game.Bob);
        var aura = Source(game, AuraWords, aura: true);
        var otherGoader = seats == 2 ? game.Bob : game.Carol;
        Assert.Single(aura.Abilities.OfType<FrameBuildContext.StaticAbility>());
        Assert.Null(game.Game.GoaderIdsInTurnOrder(first));

        aura.AttachTo(first);
        Check(first, 4, game.Alice);
        Assert.True(game.Game.Goad(otherGoader, first));
        aura.AttachTo(second);
        Check(first, 2, otherGoader);
        Check(second, 4, game.Alice);

        aura.ChangeController(game.Bob);
        second.ChangeController(game.Alice);
        Check(second, 4, game.Bob);
        var suppress = AbilityEffects.LoseAll(aura);
        game.Services.Effects.Register(suppress);
        Check(second, 2);
        game.Services.Effects.Unregister(suppress);
        Check(second, 4, game.Bob);

        aura.Unattach();
        Check(second, 2);
        Check(first, 2, otherGoader);

        void Check(Permanent host, int power, params Player[] goaders)
        {
            Assert.Equal(power, host.GetEffectivePower());
            Assert.Equal(power, host.GetEffectiveToughness());
            Assert.Equal(goaders.Select(p => p.Id).ToArray(), game.Game.GoaderIdsInTurnOrder(host) ?? []);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheGroupsBonusAndGoadFollowTheCurrentSubtypeAndCopiedSource(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var animal = Ready(game, game.Bob);
        var source = Source(game, TribbleWords);
        var late = Ready(game, game.Bob);
        var type = TypeEffects.AddSubtype(animal, CardSubtype.Tribble);
        game.Services.Effects.Register(type);
        game.Services.Effects.Register(TypeEffects.AddSubtype(late, CardSubtype.Tribble));
        Assert.Equal(3, animal.GetEffectivePower());
        Assert.Equal(2, late.GetEffectiveToughness());
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(late));

        var copy = Ready(game, game.Bob);
        using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, copy, source);
        Assert.Equal(4, animal.GetEffectivePower());
        Assert.Equal([game.Alice.Id, game.Bob.Id], game.Game.GoaderIdsInTurnOrder(animal));

        game.Services.Effects.Unregister(type);
        Assert.Equal(2, animal.GetEffectivePower());
        Assert.Null(game.Game.GoaderIdsInTurnOrder(animal));

        game.Leave(source, ZoneType.Graveyard);
        Assert.Equal(3, late.GetEffectivePower());
        Assert.Equal([game.Bob.Id], game.Game.GoaderIdsInTurnOrder(late));
        game.Leave(copy, ZoneType.Exile);
        Assert.Equal(2, late.GetEffectivePower());
        Assert.Null(game.Game.GoaderIdsInTurnOrder(late));
    }

    [Theory]
    [InlineData("Koloth, Tribble Hunter")]
    [InlineData(null)]
    public void GroupGoadNeedsNoMoveHandlersAcrossEntriesAndAbilityChanges(string? name)
    {
        using var game = new TestGame();
        var host = Ready(game, game.Bob);
        game.Services.Effects.Register(TypeEffects.AddSubtype(host, CardSubtype.Tribble));
        var source = name is null
            ? Source(game, "Creatures your opponents control are goaded.", zone: ZoneType.Hand)
            : (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var bus = (EventBus)game.Services.EventBus;
        var handlers = bus.HandlerCount;
        var requirements = game.Services.AttackRestrictions.RequirementCount;

        for (var entry = 0; entry < 2; entry++)
        {
            game.MoveOntoBattlefield(game.Alice, source);
            Check(goaded: true);
            var suppress = AbilityEffects.LoseAll(source);
            game.Services.Effects.Register(suppress);
            Check(goaded: false);
            game.Services.Effects.Unregister(suppress);
            Check(goaded: true);
            game.Leave(source, ZoneType.Exile);
            Check(goaded: false);
        }

        // A resolved goad still needs move tracking when static goad has already opened the seat index.
        Assert.True(game.Game.Goad(game.Alice, host));
        Assert.Equal(handlers + 2, bus.HandlerCount);
        game.Leave(host, ZoneType.Exile);
        Assert.Equal(requirements, game.Services.AttackRestrictions.RequirementCount);

        void Check(bool goaded)
        {
            Assert.Equal(goaded ? [game.Alice.Id] : [], game.Game.GoaderIdsInTurnOrder(host) ?? []);
            Assert.Equal(requirements + (goaded ? 2 : 0), game.Services.AttackRestrictions.RequirementCount);
            Assert.Equal(handlers, bus.HandlerCount);
        }
    }

    [Fact]
    public void OpponentGroupsFollowControlChangesOnATeam()
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        var allied = Ready(game, game.Bob);
        var opponent = Ready(game, game.Carol);
        var source = Source(game, "Creatures your opponents control are goaded.");
        Assert.Null(game.Game.GoaderIdsInTurnOrder(allied));
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(opponent));
        opponent.ChangeController(game.Bob);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(opponent));
        source.ChangeController(game.Carol);
        Assert.Equal([game.Carol.Id], game.Game.GoaderIdsInTurnOrder(opponent));
        Assert.Equal([game.Carol.Id], game.Game.GoaderIdsInTurnOrder(allied));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void AttackRequirementsUseTheLiveGoadAndAllowFreeAttacks(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var attacker = Ready(game, game.Bob);
        Source(game, AuraWords, aura: true).AttachTo(attacker);
        var planeswalker = (Permanent)game.Place(game.Alice, "Jace Beleren");
        var judge = Request(game);
        Assert.NotNull(judge.Check(CombatPlan.None));
        Assert.Equal(1, judge.RequirementsObeyed(attacker, planeswalker));
        if (seats == 2)
        {
            Assert.Null(judge.Check(Attack(game.Alice)));
            Assert.Null(judge.Check(Attack(planeswalker)));
        }
        else
        {
            Assert.Contains("must attack a player other than the one who goaded it", judge.Check(Attack(game.Alice)));
            Assert.Contains("must attack a player other than the one who goaded it", judge.Check(Attack(planeswalker)));
            Assert.Null(judge.Check(Attack(game.Carol)));
            if (seats == 4)
            {
                Assert.True(game.Game.Goad(game.Carol, attacker));
                Assert.Equal(3, judge.RequirementsObeyed(attacker, game.Alice));
                Assert.Equal(4, judge.RequirementsObeyed(attacker, game.Players[3]));
                Assert.Null(judge.Check(Attack(game.Players[3])));
            }
        }

        foreach (var player in game.Players.Skip(2)) game.Place(player, "Ghostly Prison");
        Assert.Null(Request(game).Check(Attack(game.Alice)));
        game.Services.Effects.Register(RuleEffects.Cant(CombatRestriction.CannotAttack, attacker));
        Assert.Null(Request(game).Check(CombatPlan.None));
        Assert.NotNull(Request(game).Check(Attack(game.Alice)));

        CombatPlan Attack(object defender) => new([new(attacker, defender)]);
    }

    [Fact]
    public async Task AFreeBattleCanSatisfyTheAttackButDoesNotSatisfyThePlayerRequirement()
    {
        using var floor = TestGame.AtLeastSeats(3);
        using var game = new TestGame();
        var attacker = Ready(game, game.Bob);
        Source(game, AuraWords, aura: true).AttachTo(attacker);
        game.Script(game.Bob).QueueChoice(_ => [game.Carol]);
        var battle = await game.EnterAsync(game.Bob, "Invasion of Gobakhan // Lightshield Array");
        var plan = new CombatPlan([new(attacker, battle)]);
        Assert.Equal(1, Request(game).RequirementsObeyed(attacker, battle));
        Assert.NotNull(Request(game).Check(plan));

        game.Services.Effects.Register(RuleEffects.ForbidsAttackThisTurn(attacker, AttackedKinds.Player, ObjectFilter.Any));
        var request = Request(game);
        Assert.Equal(1, request.RequirementsToObey);
        Assert.Null(request.Check(plan));
        Assert.NotNull(request.Check(CombatPlan.None));
    }

    [Theory]
    [InlineData("Enchanted creature gets +2/+2, has deathtouch, and is goaded.")]
    [InlineData("Enchanted creature gets +2/+2 and is goaded until end of turn.")]
    [InlineData("Enchanted creature gets and is goaded.")]
    [InlineData("Enchanted creature gets +2/+2 and is goaded and can't block.")]
    [InlineData("Creatures your opponents control with power less than this creature's power are goaded.")]
    public void ALineWithAnUnprovedOperationStaysUnread(string words)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Enchantment — Aura", OracleText = words };
        Assert.Null(new StaticGoadFamily().Read(card, words));
    }

    private static AttackRequest Request(TestGame game) =>
        new(game.Bob, CombatDeclarationRules.EligibleAttackers(game.Bob, game.Players, game.Services.Effects),
            game.Players, game.Services.Effects, game.Services.AttackRestrictions);

    private static Permanent Ready(TestGame game, Player player)
    {
        var creature = (Permanent)game.Place(player, "Grizzly Bears");
        creature.ClearSummoningSickness();
        return creature;
    }

    internal static Permanent Source(TestGame game, string words, bool aura = false, ZoneType zone = ZoneType.Battlefield)
    {
        const string name = "Static goad fixture";
        var card = new CardEntity { Name = name, TypeLine = aura ? "Enchantment — Aura" : "Enchantment", OracleText = words };
        var family = new StaticGoadFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, words));
        var build = CardDefinition.Enchantment(name, "{1}").WithAbility(Assert.Single(family.Define(reading)!.Value));
        if (aura) build.WithSubtypes(CardSubtype.Aura).WithAbility(new EnchantCreatureFamily.EnchantCreatureDef());
        return game.Place(game.Alice, (Permanent)DefinitionBuild.Build(build.Build(), game.Alice), zone);
    }
}
