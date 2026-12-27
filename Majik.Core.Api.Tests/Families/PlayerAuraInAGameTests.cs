using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PlayerAuraInAGameTests
{
    internal const string Head = "Whenever enchanted player is attacked";
    private const string Witness = "draw a card";
    // The strict Aura gate admits this identity. Only the fixture's generated lines run in these games.
    private const string Fixture = "Madcap Skills";

    [Fact]
    public void OpulenceReadsOnlyItsEnchantLine()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Curse of Opulence")!;
        var enchant = new EnchantCreatureFamily();
        var reading = enchant.Read(card, "Enchant player");
        Assert.NotNull(reading);
        Assert.Equal("Enchant player", enchant.TryRender(reading));
        Assert.Single(DefinitionGenerator.Readers, family => family.Read(card, "Enchant player") is not null);
        Assert.Null(enchant.Read(card, "Enchant player you don't control"));
        Assert.Null(enchant.Read(card, "Enchant opponent with hexproof"));
        Assert.Null(DefinitionGenerator.Generate(card).Card);
    }

    [Theory]
    [InlineData("player", true)]
    [InlineData("opponent", false)]
    public async Task AGeneratedAuraOffersAndEnchantsThePrintedKindOfPlayer(string clause, bool self)
    {
        using var game = new TestGame(carol: new(), dave: new(),
            seatTeams: System.Collections.Immutable.ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 1).Add(2, 0).Add(3, 1));
        var aura = Make(game, clause);
        game.AddMana(game.Alice, "R");
        game.Place(game.Bob, "Grizzly Bears");
        var host = self ? game.Alice : game.Bob;
        var offers = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, host));
        Assert.Equal(self ? game.Players.Cast<object>() : [game.Bob, game.Players[3]], offers);
        await game.ResolveAsync();
        Assert.Same(host, aura.Enchanted);
        Assert.Same(game.Alice, aura.Controller);
        Assert.Equal(ZoneType.Battlefield, aura.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HexproofStopsTargetingButAllowsUntargetedEntry(bool afterCast)
    {
        using var game = new TestGame();
        var aura = Make(game, "opponent");
        var grant = new object();
        game.AddMana(game.Alice, "R");

        if (afterCast) Assert.True(await game.CastAsync(game.Alice, aura, game.Bob), CastRefusals(game));
        using (game.Game.EnterScope()) PlayerStaticAbilities.AddHexproof(grant, game.Bob);
        if (afterCast)
        {
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, aura.Zone);
        }
        else
        {
            var context = game.Context(game.Alice);
            var definition = context.SpellDefinitions!(aura, game.Alice)!;
            Assert.False(TargetFeasibility.HasLegalTargets(definition, context, aura));
        }

        var entrant = Make(game, "opponent");
        game.MoveOntoBattlefield(game.Alice, entrant);
        Assert.Same(game.Bob, entrant.Enchanted);
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Battlefield, entrant.Zone);

        using (game.Game.EnterScope())
            PlayerStaticAbilities.AddProtectionFromCardType(new object(), game.Bob, CardType.Enchantment);
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, entrant.Zone);
        var blocked = Make(game, "opponent");
        game.MoveOntoBattlefield(game.Alice, blocked);
        Assert.Equal(ZoneType.Hand, blocked.Zone);
    }

    [Theory]
    [InlineData("player", ZoneType.Battlefield)]
    [InlineData("opponent", ZoneType.Graveyard)]
    public void TheAuraUsesItsCurrentControllerForAttachmentLegality(string clause, ZoneType expected)
    {
        using var game = new TestGame();
        var aura = Make(game, clause);
        game.Script(game.Alice).QueueChoice(_ => [game.Bob]);
        game.MoveOntoBattlefield(game.Alice, aura);
        Assert.Same(game.Bob, aura.Enchanted);
        aura.ChangeController(game.Bob);
        game.CheckStateBasedActions();
        Assert.Equal(expected, aura.Zone);
    }

    [Theory]
    [InlineData("player", 3)]
    [InlineData("player", 100)]
    [InlineData("planeswalker", 3)]
    [InlineData("battle", 3)]
    public async Task TheAuraTriggersOnceOnlyWhenAttackersAreDeclaredAtTheEnchantedPlayer(string kind, int count)
    {
        using var game = new TestGame(alice: new(Deck: ["Mountain"]), carol: new(), dave: new());
        var aura = Make(game, "player", includeWitness: true);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, aura, game.Alice), CastRefusals(game));
        await game.ResolveAsync();
        object defender = game.Alice;
        if (kind == "planeswalker") defender = game.Place(game.Alice, "Karn, the Great Creator");
        if (kind == "battle")
        {
            game.Script(game.Carol).QueueChoice(_ => [game.Alice]);
            var battle = (Permanent)await game.EnterAsync(game.Carol, "Invasion of Gobakhan // Lightshield Array");
            Assert.Equal(game.Alice.Id, battle.BattleProtectorId);
            await game.ResolveAsync();
            defender = battle;
        }
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers);
        var attack = Enumerable.Range(0, count).Select(_ => (Ready(game, game.Bob), defender)).ToArray();
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Bob, attack);
        game.Game.Combat!.PutAttacking(Ready(game, game.Bob), AttackTarget.Player(game.Alice));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Bob);
        var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();
        if (kind == "player")
            Assert.Same(game.Alice, Assert.Single(firings).TriggeringPlayer);
        else
            Assert.Empty(firings);
        await game.ResolveAsync();
        Assert.Equal(kind == "player" ? 1 : 0, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFiringKeepsItsDefenderAfterTheAuraMovesOrLeaves(bool leave)
    {
        using var game = new TestGame(alice: new(Deck: ["Mountain"]), carol: new(), dave: new());
        var aura = Make(game, "player", includeWitness: true);
        var dave = game.Players[3];
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, aura, game.Carol), CastRefusals(game));
        await game.ResolveAsync();
        var first = Ready(game, game.Bob);
        var second = Ready(game, game.Bob);
        var redirected = Ready(game, game.Bob);
        var putAttacking = Ready(game, game.Bob);
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers);
        var before = PutCountersCostInAGameTests.Fork(game.Game);
        Assert.Same(before.Game.Players[2], ((Permanent)before.State.CardMap[aura.InstanceId]).Enchanted);

        await DefendingPlayerDamageInAGameTests.Declare(game, game.Bob,
            (first, game.Carol), (second, game.Carol), (redirected, dave));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Bob);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
        Assert.Same(game.Carol, firing.TriggeringPlayer);
        var combat = game.Game.Combat!;
        using (game.Game.EnterScope())
        {
            aura.AttachAura(dave);
            aura.ChangeController(game.Bob);
            if (leave) game.Leave(aura, ZoneType.Graveyard);
            var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            var copy = OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, game.Bob, game.Services.EventBus);
            Assert.Same(game.Carol, copy.TriggeringPlayer);

            // CR 508.6: the original ability rewards Bob once, and Bob's copy excludes Bob.
            Assert.Equal(new object[] { game.Bob }, Opponents(game.Alice, firing));
            Assert.Empty(Opponents(game.Bob, copy));
            game.Leave(first, ZoneType.Graveyard);
            Assert.True(combat.Reselect(second.Ref, AttackTarget.Player(dave)));
            Assert.Empty(Opponents(game.Alice, firing));
            combat.PutAttacking(putAttacking, AttackTarget.Player(game.Carol));
            Assert.Equal(new object[] { game.Bob }, Opponents(game.Alice, firing));
            Assert.Equal(2, game.Services.Stack.GetAll().Count());
        }

        var after = PutCountersCostInAGameTests.Fork(game.Game);
        Assert.True(after.State.IsComplete);
        Assert.All(after.Game.Services.Stack.GetAll().OfType<TriggeredAbility>(),
            pending => Assert.Same(after.Game.Players[2], pending.TriggeringPlayer));
        if (!leave) Assert.Same(after.Game.Players[3], ((Permanent)after.State.CardMap[aura.InstanceId]).Enchanted);
        Assert.Same(before.Game.Players[2], ((Permanent)before.State.CardMap[aura.InstanceId]).Enchanted);
        await game.ResolveAsync();
        await game.ResolveAsync();
        Assert.Equal(1, game.Alice.Zones.Hand.Count);

        IReadOnlyList<object> Opponents(Player controller, TriggeredAbility pending) =>
            new Affected.OpponentsAttackingThatPlayer().Resolve(new EffectContext(
                new ResolutionContext(controller, null, game.Context(controller), []) { TriggeringPlayer = pending.TriggeringPlayer }, aura));
    }

    [Fact]
    public async Task CopyOfTheAuraChoosesItsOwnHostAndFallsOffWhenThatSeatLeaves()
    {
        using var game = new TestGame(alice: new(Deck: ["Mountain"]), carol: new(), dave: new());
        var aura = Make(game, "opponent", includeWitness: true);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, aura, game.Carol), CastRefusals(game));
        await game.ResolveAsync();
        game.Script(game.Alice).QueueChoice(_ => [game.Bob]);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = (Permanent)Assert.Single(TokenFactory.CreateCopies(aura, game.Alice, 1, game.Services.Zones));
        Assert.Same(game.Carol, aura.Enchanted);
        Assert.Same(game.Bob, copy.Enchanted);

        var departure = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Equal(ZoneType.Battlefield, copy.Zone);
    }

    [Theory]
    [InlineData("heuristic", "Curse of Opulence", false)]
    [InlineData("client", "Curse of Opulence", false)]
    [InlineData("heuristic", "Paradox Haze", true)]
    [InlineData("client", "Paradox Haze", true)]
    public async Task BothBotsChooseAPlayerFromThePrintedEffect(string strategy, string name, bool self)
    {
        using var game = new TestGame();
        var aura = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Enchantment(name, "{R}").WithSubtype(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(EnchantCreatureFamily.Host.Player))
                .Build(), game.Alice), ZoneType.Hand);
        IPlayerAgent bot = strategy == "heuristic" ? new HeuristicBotAgent()
            : new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 31));
        var context = game.Context(game.Alice);
        var request = Assert.Single(context.SpellDefinitions!(aura, game.Alice)!.TargetRequests);
        var candidates = TargetEvaluator.Candidates(request.Spec, context, new TargetChooser(game.Alice, aura));
        context.Stack.BeginCast(aura, game.Alice, aura.InstanceId);
        var chosen = Assert.IsType<Player>(Assert.Single(await bot.ChooseTargetsAsync(context, request.WithCandidates(candidates))));
        context.Stack.EndCast(aura);
        Assert.Equal(self, ReferenceEquals(game.Alice, chosen));

        game.SetAgent(game.Alice, bot);
        game.MoveOntoBattlefield(game.Alice, aura);
        Assert.Same(chosen, aura.Enchanted);
    }

    internal static Permanent Ready(TestGame game, Player seat)
    {
        var creature = TriggerEventGame.Creature(game, seat);
        creature.ClearSummoningSickness();
        return creature;
    }

    private static string CastRefusals(TestGame game) => string.Join("; ", game.Script(game.Alice).ActionsReversed);

    private static Permanent Make(TestGame game, string clause, bool includeWitness = false)
        => (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(Generate(clause, includeWitness), game.Alice), ZoneType.Hand);

    private static CardDefinition Generate(string clause, bool includeWitness)
    {
        var row = new CardEntity
        {
            Name = Fixture, TypeLine = "Enchantment — Aura", ManaCost = "{R}", Layout = "normal",
            OracleText = $"Enchant {clause}" + (includeWitness ? $"\n{Head}, {Witness}." : ""),
        };
        var generated = DefinitionGenerator.Generate(row);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        var emitted = DefinitionSource.Write(generated.Card!);
        Assert.Contains(clause == "player" ? "Host.Player" : "Host.Opponent", emitted);
        if (includeWitness) Assert.Contains("AgainstEnchantedPlayer = true", emitted);
        return generated.Card!.Definition;
    }
}
