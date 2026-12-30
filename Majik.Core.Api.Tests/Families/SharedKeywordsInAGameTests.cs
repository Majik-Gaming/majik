using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SharedKeywordsInAGameTests
{
    private static Affected.Each CreaturesYouControl() =>
        new(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PreviouslyGrantedFlyingSharesButASuppressedKeywordDoesNot(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = Put(game, game.Alice, "Recipient");
        var donor = Put(game, game.Alice, "Donor");
        var suppressed = Put(game, game.Alice, "Suppressed donor", "Trample");
        var opposingDonor = Put(game, game.Bob, "Opposing donor", "Vigilance");
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(donor, "Flying"));
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(suppressed));

        await Share(game, "Flying", "Trample", "Vigilance");

        host.HasEffectiveKeyword("Flying").Should().BeTrue();
        host.HasEffectiveKeyword("Trample").Should().BeFalse();
        host.HasEffectiveKeyword("Vigilance").Should().BeFalse();
        opposingDonor.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    [Theory]
    [InlineData(2, "Island", true)]
    [InlineData(4, "Swamp", true)]
    [InlineData(4, "Forest", false)]
    public async Task WalksOnlyPastTheLandsThatWereActuallyShared(int seats, string land, bool walks)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var attacker = Put(game, game.Alice, "Recipient");
        attacker.ClearSummoningSickness();
        Put(game, game.Alice, "Islandwalker", "Islandwalk");
        Put(game, game.Alice, "Swampwalker", "Swampwalk");
        var blocker = Put(game, game.Bob, "Blocker");
        game.Place(game.Bob, land);
        await Share(game, "Landwalk");

        attacker.HasEffectiveKeyword("Islandwalk").Should().BeTrue();
        attacker.HasEffectiveKeyword("Swampwalk").Should().BeTrue();
        attacker.HasEffectiveKeyword("Landwalk").Should().BeFalse();
        attacker.HasEffectiveKeyword("Forestwalk").Should().BeFalse();
        var proposed = new BlockPlan([new(blocker, attacker)]);
        var offer = new BlockRequest(game.Bob, [attacker], [blocker], game.Services.Effects);
        (offer.Check(proposed) is null).Should().Be(!walks);
        var fought = await KeywordLines.Fight(game, game.Alice, [attacker],
            walks ? [] : [(blocker, attacker)]);
        fought.Blocked(blocker, attacker).Should().Be(!walks);
        fought.DealtBy(attacker, game.Bob).Should().Be(walks ? 3 : 0);
    }

    [Theory]
    [InlineData(2, "Flying", false)]
    [InlineData(4, "Flying", true)]
    [InlineData(2, "Fear", false)]
    [InlineData(4, "Fear", true)]
    public async Task EvasionUsesTheActualBlockerAndBotsCanAttackWithIt(int seats, string keyword, bool permitted)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var attacker = Put(game, game.Alice, "Recipient");
        attacker.ClearSummoningSickness();
        Put(game, game.Alice, "Donor", keyword);
        var blocker = IntrinsicColorProtectionInAGameTests.Source(game, game.Bob,
            permitted && keyword == "Fear" ? [ManaColor.Black] : [], flying: permitted && keyword == "Flying");
        game.Bob.SetLifeTotal(3);
        IPlayerAgent[] agents = [new HeuristicBotAgent(), BotSeat.Create(game.Alice, "Default", 1, "heuristic")];
        await Share(game, keyword);

        var proposed = new BlockPlan([new(blocker, attacker)]);
        var offer = new BlockRequest(game.Bob, [attacker], [blocker], game.Services.Effects);
        (offer.Check(proposed) is null).Should().Be(permitted);
        if (!permitted)
            foreach (var agent in agents)
            {
                game.SetAgent(game.Alice, agent);
                var attack = await agent.DeclareAttackersAsync(game.Context(game.Alice), [attacker]);
                attack.Attackers.Should().ContainSingle(a => a.Attacker == attacker && Equals(a.DefendingPlayerOrPlaneswalker, game.Bob));
            }
        game.SetAgent(game.Alice, game.Script(game.Alice));
        var fought = await KeywordLines.Fight(game, game.Alice, [attacker],
            permitted ? [(blocker, attacker)] : []);
        fought.Blocked(blocker, attacker).Should().Be(permitted);
        fought.DealtBy(attacker, game.Bob).Should().Be(permitted ? 0 : 3);
    }

    [Theory]
    [InlineData(2, "First strike", 3, 0, false)]
    [InlineData(4, "Double strike", 6, 0, false)]
    [InlineData(2, "Trample", 3, 2, false)]
    [InlineData(4, "Vigilance", 3, 0, true)]
    public async Task CombatUsesTheSharedStrikeTrampleAndVigilance(
        int seats, string keyword, int unblockedDamage, int blockedDamage, bool untapped)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var unblocked = Put(game, game.Alice, "Unblocked recipient");
        var blocked = Put(game, game.Alice, "Blocked recipient");
        unblocked.ClearSummoningSickness();
        blocked.ClearSummoningSickness();
        Put(game, game.Alice, "Donor", keyword);
        var strike = keyword is "First strike" or "Double strike";
        var blocker = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Blocker", "{0}", strike ? 5 : 1, 1).Build(), game.Bob));
        await Share(game, "First strike", "Double strike", "Trample", "Vigilance");

        blocked.HasEffectiveKeyword("First strike").Should().Be(keyword == "First strike");
        blocked.HasEffectiveKeyword("Double strike").Should().Be(keyword == "Double strike");
        var fought = await KeywordLines.Fight(game, game.Alice, [unblocked, blocked], (blocker, blocked));
        fought.Blocked(blocker, blocked).Should().BeTrue();
        fought.DealtBy(unblocked, game.Bob).Should().Be(unblockedDamage);
        fought.DealtBy(blocked, game.Bob).Should().Be(blockedDamage);
        fought.DealtBy(blocker, blocked).Should().Be(strike ? 0 : 1);
        unblocked.IsTapped.Should().Be(!untapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ProtectionAndQualifiedHexproofAffectTargetsDamageAndBlocks(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = Put(game, game.Alice, "Recipient");
        var donor = Put(game, game.Alice, "Donor");
        var otherDonor = Put(game, game.Alice, "Other donor");
        var mother = (Permanent)game.Place(game.Alice, "Mother of Runes");
        mother.ClearSummoningSickness();
        game.Script(game.Alice).QueueChoice(request => [request.Single(item => item.ToString() == "Red")]);
        (await game.ActivateAsync(game.Alice, mother.Abilities.OfType<ActivatedAbility>().Single(), donor)).Should().BeTrue();
        await game.ResolveAsync();
        otherDonor.AddAbility(new ProtectionAbility("red and from green"));
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(otherDonor, "Hexproof from white"));

        await Share(game, "Protection", "Hexproof");

        host.Abilities.OfType<ProtectionAbility>().Select(a => a.Quality).Should().BeEquivalentTo("red", "green");
        host.HasEffectiveKeyword("Protection").Should().BeFalse();
        host.HasEffectiveKeyword("Hexproof").Should().BeFalse();

        game.SetTurn(game.Bob);
        using var scope = game.Game.EnterScope();
        foreach (var color in new[] { ManaColor.Red, ManaColor.Green, ManaColor.White, ManaColor.Blue })
        {
            var source = IntrinsicColorProtectionInAGameTests.Source(game, game.Bob, [color]);
            var protects = color is ManaColor.Red or ManaColor.Green;
            var targetable = color == ManaColor.Blue;
            var offer = new BlockRequest(game.Bob, [host], [source], game.Services.Effects);
            (offer.Check(new BlockPlan([new(source, host)])) is null).Should().Be(!protects);
            DamageFunnel.Deal(host, 1, source, bus: game.Services.Replacements).Should().Be(protects ? 0 : 1);
            var spell = (Card)DefinitionBuild.Build(CardDefinition.Instant("Target witness", "{0}").WithColorIndicator(color)
                .WithSpell(new SpellDef(Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.Tap(new Affected.Target(0))))
                .Build(), game.Bob);
            game.Place(game.Bob, spell, ZoneType.Hand);
            game.Script(game.Bob).OtherTargets = request =>
            {
                request.LegalCandidates.Contains(host).Should().Be(targetable);
                return [targetable ? host : source];
            };
            (await game.CastAsync(game.Bob, spell)).Should().BeTrue();
            await game.ResolveAsync();
            host.IsTapped.Should().Be(targetable);
        }
    }

    [Fact]
    public async Task EffectiveCountersAndTheResolutionGroupAreFixedUntilCleanup()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var recipient = Put(game, game.Alice, "Recipient");
        var donor = Put(game, game.Alice, "Donor");
        var departingOwner = Put(game, game.Carol, "Borrowed donor", "Vigilance");
        departingOwner.ChangeController(game.Alice);
        var stale = Put(game, game.Alice, "Lifelink counter donor");
        CountersService.Add(stale, CounterType.Lifelink, 1, putBy: game.Alice);
        await CastSharing(game, game.Alice, "Flying", "Vigilance", "Lifelink", "Trample");
        CountersService.Add(donor, CounterType.Flying, 1, putBy: game.Alice);
        Fx.RemoveCounter(stale, CounterType.Lifelink);
        var arrivedInResponse = Put(game, game.Alice, "Arrived in response");

        await game.ResolveAsync();

        Fx.RemoveCounter(donor, CounterType.Flying);
        ScenarioKit.Leave(game, donor);
        var leaving = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await leaving.WaitAsync(HangGuard.Bound);
        recipient.ChangeController(game.Bob);
        var arrivedAfterward = Put(game, game.Alice, "Arrived afterward");
        recipient.HasEffectiveKeyword("Flying").Should().BeTrue();
        recipient.HasEffectiveKeyword("Vigilance").Should().BeTrue();
        recipient.HasEffectiveKeyword("Lifelink").Should().BeFalse();
        arrivedInResponse.HasEffectiveKeyword("Flying").Should().BeTrue();
        arrivedAfterward.HasEffectiveKeyword("Flying").Should().BeFalse();

        var oldRef = arrivedInResponse.Ref;
        game.Leave(arrivedInResponse, ZoneType.Exile);
        game.Place(game.Alice, arrivedInResponse);
        arrivedInResponse.Ref.Should().NotBe(oldRef);
        arrivedInResponse.HasEffectiveKeyword("Flying").Should().BeFalse();
        await game.RunTurnAsync(game.Bob);
        recipient.HasEffectiveKeyword("Flying").Should().BeFalse();
        recipient.HasEffectiveKeyword("Vigilance").Should().BeFalse();
    }

    [Fact]
    public async Task AnAbilityOnTheStackSharesWithItsRecipientsAfterItsSourceLeaves()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var recipient = Put(game, game.Alice, "Recipient");
        var donor = Put(game, game.Bob, "Opponent's flyer", "Flying");
        var quoted = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{0}")), default,
            EffectDef.Grant(new Affected.ThisObject(), "Haste"), TimingDef.AnyTime);
        donor.AddAbility(quoted.Bind(donor, game.Bob));
        var opponents = new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.AnOpponentControls));
        var snapshot = new EffectDef.ShareKeywords(opponents, CreaturesYouControl(), Seq.Of("Flying", "Haste"));
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(CardDefinition.Artifact("Sharing fixture", "{0}")
            .WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{0}")), default, snapshot, TimingDef.AnyTime))
            .Build(), game.Alice));

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        ScenarioKit.Leave(game, source);
        await game.ResolveAsync();

        donor.HasEffectiveKeyword("Flying").Should().BeTrue();
        donor.HasEffectiveKeyword("Haste").Should().BeFalse();
        recipient.HasEffectiveKeyword("Flying").Should().BeTrue();
        recipient.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Theory]
    [InlineData("Hexproof from white and from black", false)]
    [InlineData("Hexproof from each color", true)]
    public async Task QualifiedHexproofKeepsOnlyDistinctIndividualQualities(string compound, bool eachColor)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var recipient = Put(game, game.Alice, "Recipient");
        var pair = Put(game, game.Alice, "Donor with paired hexproof");
        var white = Put(game, game.Alice, "Donor with white hexproof");
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(pair, compound));
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(white, "Hexproof from white"));

        await Share(game, "Hexproof");

        string[] expected = eachColor
            ? ["Hexproof from white", "Hexproof from blue", "Hexproof from black", "Hexproof from red", "Hexproof from green"]
            : ["Hexproof from white", "Hexproof from black"];
        game.Services.Effects.EffectiveKeywords(recipient).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task LayerSixSuppliedProtectionIsFrozenAndSuppressedProtectionIsAbsent()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var recipient = Put(game, game.Alice, "Recipient");
        var first = Put(game, game.Alice, "Donor with live Equipment");
        var second = Put(game, game.Alice, "Donor with suppressed protection");
        second.AddAbility(new ProtectionAbility("blue"));
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(second));
        var equipment = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Artifact("Pair fixture", "{0}").WithSubtypes(CardSubtype.Equipment).Build(), game.Alice));
        equipment.AttachTo(first);
        game.Services.Effects.Register(AbilityEffects.AttachedHas(equipment, GrantedAbility.Protection("red")));
        game.Services.Effects.Register(AbilityEffects.AttachedHas(equipment, GrantedAbility.Protection("green")));

        await Share(game, "Protection");
        equipment.Unattach();
        ScenarioKit.Leave(game, first);
        recipient.Abilities.OfType<ProtectionAbility>().Select(p => p.Quality).Should().BeEquivalentTo("red", "green");
    }

    [Fact]
    public async Task OneKeywordReadPerDonorAndOnlyDistinctGiftsAtOneHundredCreatures()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        for (var index = 0; index < 100; index++)
            Put(game, game.Alice, $"Donor {index}", "Flying");
        await CastSharing(game, game.Alice, "Flying", "Fear", "First strike", "Double strike",
            "Landwalk", "Protection", "Trample", "Vigilance");
        var before = game.Services.Effects.KeywordPasses;
        var grants = game.Record<Majik.Core.Events.ContinuousEffectAddedEvent>();

        await game.ResolveAsync();

        (game.Services.Effects.KeywordPasses - before).Should().Be(100);
        grants.Should().HaveCount(100);
    }

    private static Permanent Put(TestGame game, Player owner, string name, params string[] keywords)
    {
        var definition = CardDefinition.Creature(name, "{0}", 3, 5);
        foreach (var keyword in keywords) definition.WithKeyword(keyword);
        return game.Place(owner, (Permanent)DefinitionBuild.Build(definition.Build(), owner));
    }

    private static async Task Share(TestGame game, params string[] keywords)
    {
        await CastSharing(game, game.Alice, keywords);
        await game.ResolveAsync();
    }

    private static async Task CastSharing(TestGame game, Player caster, params string[] keywords)
    {
        var spell = MakeSpell(caster, Sharing(keywords));
        game.Place(caster, spell, ZoneType.Hand);
        (await game.CastAsync(caster, spell)).Should().BeTrue();
    }

    private static EffectDef.ShareKeywords Sharing(params string[] keywords) =>
        new(CreaturesYouControl(), CreaturesYouControl(), Seq.Of(keywords));

    private static Card MakeSpell(Player caster, EffectDef effect) =>
        (Card)DefinitionBuild.Build(CardDefinition.Instant("Share keywords fixture", "{0}")
            .WithSpell(new SpellDef(default, effect)).Build(), caster);
}
