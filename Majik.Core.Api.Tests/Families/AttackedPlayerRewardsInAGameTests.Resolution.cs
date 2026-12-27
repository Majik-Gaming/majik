using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttackedPlayerRewardsInAGameTests
{
    [Theory, SecondEffectCase]
    [InlineData("remove", false)]
    [InlineData("one left", true)]
    [InlineData("redirect", false)]
    [InlineData("depart", false)]
    public async Task OnlyAttackersStillAtThePlayerAreRewarded(string response, bool rewarded)
    {
        using var game = OpponentAttackThresholdInAGameTests.Table(4);
        var knight = game.Players[3];
        await Enchant(game, Opulence, game.Alice, game.Carol);
        var walkers = game.Place(game.Carol, "Karn, the Great Creator");
        var attackers = await Attack(game, game.Bob, game.Carol, response == "one left" ? 2 : 1);
        if (response == "depart")
        {
            var departure = game.Game.ConcedeWhenNextChecked(game.Bob);
            await game.ResolveAsync();
            await departure.WaitAsync(HangGuard.Bound);
        }
        else
        {
            using (game.Game.EnterScope())
            {
                if (response == "redirect")
                    Assert.True(game.Game.Combat!.Reselect(attackers[0].Ref, AttackTarget.Planeswalker((Permanent)walkers)));
                else
                    game.Leave(attackers[0], ZoneType.Graveyard);
            }
            await game.ResolveAsync();
        }

        Assert.Single(Tokens(game.Alice));
        Assert.Equal(rewarded ? 1 : 0, Tokens(game.Bob).Count());
        Assert.Empty(Tokens(game.Carol));
        Assert.Empty(Tokens(knight));
    }

    [Theory]
    [InlineData("player", 100, 1)]
    [InlineData("planeswalker", 3, 0)]
    [InlineData("battle", 3, 0)]
    public async Task OnlyDirectDeclarationsEarnAReward(string target, int attackers, int expected)
    {
        using var game = OpponentAttackThresholdInAGameTests.Table(4);
        await Enchant(game, Disturbance, game.Alice, game.Carol);
        object defender = game.Carol;
        if (target == "planeswalker") defender = game.Place(game.Carol, "Karn, the Great Creator");
        if (target == "battle")
        {
            var dave = game.Players[3];
            game.Script(dave).QueueChoice(_ => [game.Carol]);
            defender = await game.EnterAsync(dave, "Invasion of Gobakhan // Lightshield Array");
            await game.ResolveAsync();
        }

        await Attack(game, game.Bob, defender, attackers);
        Assert.Equal(expected, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count());
        await game.ResolveAsync();
        Assert.Equal(expected, Tokens(game.Alice).Count());
        Assert.Equal(expected, Tokens(game.Bob).Count());
    }

    [Theory]
    [InlineData("stolen")]
    [InlineData("destroyed")]
    [InlineData("copy")]
    [InlineData("controller departs")]
    public async Task PendingRewardsUseTheirOwnControllerAndDefender(string response)
    {
        using var game = OpponentAttackThresholdInAGameTests.Table(4);
        var dave = game.Players[3];
        var aura = await Enchant(game, Disturbance, game.Alice, game.Carol);
        await Enchant(game, Opulence, dave, game.Carol);
        await Attack(game, game.Bob, game.Carol, 1);
        Assert.Equal(2, game.Services.Stack.GetAll().Count());

        using (game.Game.EnterScope())
        {
            switch (response)
            {
                case "stolen":
                    aura.ChangeController(game.Bob);
                    aura.AttachAura(dave);
                    break;
                case "destroyed":
                    game.Leave(aura, ZoneType.Graveyard);
                    break;
                case "copy":
                    var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>(),
                        entry => entry.Object is TriggeredAbility firing && firing.Source == aura);
                    OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, game.Bob, game.Services.EventBus);
                    break;
            }
        }

        var departs = response == "controller departs";
        var departure = departs ? game.Game.ConcedeWhenNextChecked(game.Alice) : Task.CompletedTask;
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);
        while (game.Services.Stack.GetAll().Any()) await game.ResolveAsync();

        Assert.Equal(departs ? 0 : 1, Tokens(game.Alice).Count());
        Assert.Single(Tokens(dave));
        Assert.Equal(departs ? 1 : response == "copy" ? 3 : 2, Tokens(game.Bob).Count());
        Assert.Empty(Tokens(game.Carol));
    }

    [Fact]
    public async Task ARecipientCanConcedeDuringItsReplacementChoice()
    {
        using var game = OpponentAttackThresholdInAGameTests.Table(4);
        await Enchant(game, Opulence, game.Alice, game.Carol);
        await Attack(game, game.Bob, game.Carol, 1);
        game.Services.Replacements.Register(TokenDoublerReplacement.ForController(game.Bob));
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == game.Bob,
            (intent, _) => intent with { Count = intent.Count + 1 }, tag: "Add one token"));
        var choice = new WaitingReplacementChoice();
        game.SetAgent(game.Bob, choice);

        var resolution = game.ResolveAsync();
        try
        {
            Assert.Same(choice.Asked.Task, await Task.WhenAny(resolution, choice.Asked.Task).WaitAsync(HangGuard.Bound));
            Assert.Single(Tokens(game.Alice));
            Assert.Empty(Tokens(game.Bob));
            _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        }
        finally
        {
            choice.Answer.TrySetResult(0);
        }

        await resolution.WaitAsync(HangGuard.Bound);
        Assert.True(game.Bob.HasLost);
        Assert.Single(Tokens(game.Alice));
        Assert.Empty(Tokens(game.Bob));
    }

    private sealed class WaitingReplacementChoice : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseReplacementOrderAsync(GameContext ctx, IReadOnlyList<string> options, CancellationToken ct)
        {
            Assert.Equal(2, options.Count);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }

    [Fact]
    public async Task GoldCanPayWhileTappedAndZombiesAreBlackTwoTwos()
    {
        using var game = OpponentAttackThresholdInAGameTests.Table(4);
        await Enchant(game, Opulence, game.Alice, game.Carol);
        await Enchant(game, Disturbance, game.Alice, game.Carol);
        await Attack(game, game.Bob, game.Carol, 1);
        await game.ResolveAsync();
        await game.ResolveAsync();
        foreach (var creator in new[] { game.Alice, game.Bob })
        {
            var zombie = Assert.Single(Tokens(creator), token => token.Subtypes.Contains(CardSubtype.Zombie));
            Assert.Equal(2, zombie.GetEffectivePower());
            Assert.Equal(2, zombie.GetEffectiveToughness());
            Assert.Equal(ManaColor.Black, Assert.Single(CardColors.GetColors(zombie)));
            var gold = Assert.Single(Tokens(creator), token => token.Subtypes.Contains(CardSubtype.Gold));
            Assert.Contains(CardType.Artifact, gold.CardTypes);
            gold.Tap();
            var abilities = EffectiveManaAbilities.For(gold, game.Services.Effects, creator);
            Assert.Equal(5, abilities.Count);
            Assert.All(abilities, mana => Assert.False(mana.TapsAsCost));
            var green = Assert.Single(abilities, mana => mana.ManaGenerated == ManaCost.Parse("G"));
            Assert.True(await game.ActAsync(creator, new PriorityAction.ActivateManaAbility(gold, green)));
            Assert.DoesNotContain(gold, creator.Zones.Battlefield.CardsView);
            Assert.True(creator.ManaPool.Counts.Green > 0);
        }
    }

    internal static async Task PlayReading(TestGame game, Player you, Player foe,
        Permanent source, EffectDef.AttackedPlayerRewards printed, int youCount = 1, bool sourceLeaves = false)
    {
        var old = game.Players.SelectMany(Tokens).ToHashSet();
        source.AttachAura(you);
        await Attack(game, foe, you, 3);
        if (sourceLeaves) game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        foreach (var seat in game.Players)
        {
            var made = Tokens(seat).Where(token => !old.Contains(token)).ToArray();
            Assert.Equal(seat == you ? youCount : seat == foe ? 1 : 0, made.Length);
            Assert.All(made, token => CheckToken(token, printed.Creation));
        }
    }

    private static void CheckToken(Permanent token, EffectDef creation)
    {
        switch (creation)
        {
            case EffectDef.CreateCreatureTokens creature:
                Assert.Equal(creature.ExtraTypes.Append(CardType.Creature).Order(), token.CardTypes.Order());
                Assert.Equal(creature.Power, token.GetEffectivePower());
                Assert.Equal(creature.Toughness, token.GetEffectiveToughness());
                Assert.Equal(creature.Subtypes.Order(), token.Subtypes.Order());
                Assert.Equal(creature.Colors.Order(), CardColors.GetColors(token).Order());
                Assert.Equal(creature.Keywords.Select(word => word.ToUpperInvariant()).Order(),
                    token.Abilities.OfType<KeywordAbility>().Select(ability => ability.Keyword.ToUpperInvariant()).Order());
                break;
            case EffectDef.CreatePredefinedTokens predefined:
                Assert.Equal(predefined.Token.TokenName, token.Name);
                Assert.Contains(predefined.Token.Type, token.CardTypes);
                break;
            default:
                throw new InvalidOperationException($"No token proof for {creation}.");
        }
    }
}
