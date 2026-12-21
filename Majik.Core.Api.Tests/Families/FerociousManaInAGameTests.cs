using System.Text.Json;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Proves the two separate Whisperer activations in games. The text-built four-green variant
/// exercises the same predicate while Fanatic still awaits a complete definition and proof.
/// </summary>
[Trait("Category", "Guard")]
[PlaysFamily(FerociousManaFamily.FamilyName)]
public sealed class FerociousManaInAGameTests
{
    private const string Whisperer = "Whisperer of the Wilds";
    private const string Fanatic = "Fanatic of Rhonas";
    private static FerociousManaFamily Family => FamilyRegistry.Reader<FerociousManaFamily>();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private static bool Plays(CardEntity card, PrintedLine _) => EmbeddedCardRepository.HasFactory(card.Name);

    public static TheoryData<string> Cards => Family.Cards();

    [Fact]
    [Validates(Whisperer, 1)]
    public async Task BothCardsHaveAnIndependentSingleGreenActivation()
    {
        foreach (var name in new[] { Whisperer, Fanatic })
        {
            using var game = new TestGame();
            game.SetTurn(game.Alice, turn: 2);
            var source = (Permanent)game.Place(game.Alice, name);
            source.ClearSummoningSickness();
            var enabled = source.Abilities.OfType<ManaAbility>().Where(ability => ability.CanActivate()).ToArray();
            Assert.Single(enabled).ManaGenerated.Should().Be(ManaCost.Parse("G"));

            await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, enabled[0]));

            source.IsTapped.Should().BeTrue();
            game.Alice.ManaPool.CanPay(ManaCost.Parse("G")).Should().BeTrue();
            game.Alice.ManaPool.CanPay(ManaCost.Parse("GG")).Should().BeFalse();
        }
    }

    [Fact]
    public async Task WhispererCastsAsAZeropowerTwoToughnessHumanShaman()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, turn: 2);
        var card = game.Place(game.Alice, Whisperer, ZoneType.Hand);
        game.AddMana(game.Alice, "GG");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        card.HasType(CardType.Creature).Should().BeTrue();
        card.Subtypes.Should().BeEquivalentTo([CardSubtype.Human, CardSubtype.Shaman]);
        var creature = Assert.IsAssignableFrom<Permanent>(card);
        creature.GetEffectivePower().Should().Be(0);
        creature.GetEffectiveToughness().Should().Be(2);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public Task EveryClaimPlaysItsPrintedLine(string name) =>
        OnlyLiveControlledCreaturePowerEnablesThePrintedActivation(name, Family.LinesOf(name).Single().Reading.Parameters);

    private static async Task OnlyLiveControlledCreaturePowerEnablesThePrintedActivation(string name, string output)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice, turn: 2);
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        game.Place(game.Bob, "Shivan Dragon");
        var witness = game.Place(game.Alice, new Creature("Elf witness", "", 3, 3, subtypes: [CardSubtype.Elf]));
        var lord = game.Place(game.Alice, new Creature("Elf lord", "", 1, 1));
        var mana = ManaCost.Parse(output);
        var ability = source.Abilities.OfType<ManaAbility>().Single(candidate => candidate.ManaGenerated == mana);

        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, ability));
        source.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();

        game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf));
        witness.GetEffectivePower().Should().Be(4);
        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, ability));

        source.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.CanPay(mana).Should().BeTrue();
        game.Alice.ManaPool.CanPay(ManaCost.Parse(output + "G")).Should().BeFalse();
        game.Services.Stack.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates(Whisperer, 2)]
    public async Task OrderedPaymentTestsThePrintedConditionBeforeTapping(bool sacrificeFirst)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, turn: 2);
        var source = (Permanent)game.Place(game.Alice, Whisperer);
        source.ClearSummoningSickness();
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var witness = game.Place(game.Alice, new Creature("Elf witness", "", 3, 3, subtypes: [CardSubtype.Elf]));
        var lord = game.Place(game.Alice, new Creature("Elf lord", "", 1, 1));
        game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf));
        witness.GetEffectivePower().Should().Be(4);

        var total = TotalCost.OfMana(ManaCost.Parse("WGG"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var ferocious = ManaAbilityUse.Of(source, 1);
        var sacrifice = ManaAbilityUse.Of(altar, 0) with { CostObjects = [lord] };
        var plan = Payment.PlanWith(total, context, sacrificeFirst ? [sacrifice, ferocious] : [ferocious, sacrifice]);

        Payment.Validate(total, plan, context).IsValid.Should().Be(!sacrificeFirst);
        (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().Be(!sacrificeFirst);
        source.IsTapped.Should().Be(!sacrificeFirst);
        lord.Zone.Should().Be(sacrificeFirst ? ZoneType.Battlefield : ZoneType.Graveyard);
        witness.GetEffectivePower().Should().Be(sacrificeFirst ? 4 : 3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AWhispererCopyCanSupplyItsOwnPowerBeforeTheTapCost(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Whisperer, Fanatic], repository, seats)
            .Select(refusal => refusal.Name).Should().Equal(Fanatic);

        var seat = new TestSeat(Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null,
            dave: seats == 4 ? seat : null, format: GameFormat.Commander, playersGame: true);
        var payer = game.Players[^1];
        game.SetTurn(game.Alice, turn: 2);
        var original = game.Place(game.Alice, Whisperer, ZoneType.Hand);
        game.AddMana(game.Alice, "GG");
        (await game.CastAsync(game.Alice, original)).Should().BeTrue();
        await game.ResolveAsync();
        game.SetTurn(payer, turn: 3);
        var copy = Assert.Single(TokenFactory.CreateCopies((Permanent)original, payer));
        var condition = Selector.SourceMatching(!ObjectFilter.Tapped);
        var boost = ContinuousEffectDef.Of(condition, new LayerPart.PtModify(PtFormula.Of(4, 0)));
        game.Services.Effects.Register(new DefinedStaticEffect(boost, Layer.PT_Modify, copy));
        var bear = game.Place(payer, "Grizzly Bears", ZoneType.Hand);
        var ferocious = copy.EffectiveAbilities.OfType<ManaAbility>()
            .Single(ability => ability.ManaGenerated == ManaCost.Parse("GG"));

        copy.GetEffectivePower().Should().Be(4);
        ferocious.CanActivate().Should().BeFalse();
        (await game.CastAsync(payer, bear)).Should().BeFalse();
        copy.IsTapped.Should().BeFalse();

        copy.ClearSummoningSickness();
        ferocious.CanActivate().Should().BeTrue();
        (await game.CastAsync(payer, bear)).Should().BeTrue();
        Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top).ManaSpent.From(copy.Ref).Should().Be(2);
        copy.IsTapped.Should().BeTrue();
        copy.GetEffectivePower().Should().Be(0);
        ((Permanent)original).IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task AStolenWhispererUsesItsCurrentControllersCreaturePower()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice, turn: 2);
        var source = (Permanent)game.Place(game.Alice, Whisperer);
        source.ClearSummoningSickness();
        game.Place(game.Alice, "Shivan Dragon");
        var ferocious = source.Abilities.OfType<ManaAbility>()
            .Single(ability => ability.ManaGenerated == ManaCost.Parse("GG"));
        ferocious.CanActivate().Should().BeTrue();

        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        source.ClearSummoningSickness();
        ferocious.CanActivate().Should().BeFalse();
        game.Place(game.Bob, "Shivan Dragon");
        ferocious.CanActivate().Should().BeTrue();
        game.SetTurn(game.Bob, turn: 3);
        (await game.ActAsync(game.Bob, new PriorityAction.ActivateManaAbility(source, ferocious))).Should().BeTrue();

        source.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        game.Bob.ManaPool.CanPay(ManaCost.Parse("GG")).Should().BeTrue();
    }

    [Fact]
    public async Task ThePaymentPromptAndBotReplayKeepTheOrderThatEnablesFerocious()
    {
        using var game = new TestGame();
        var payer = game.Alice;
        game.SetTurn(payer, turn: 2);
        var source = (Permanent)game.Place(payer, Whisperer);
        var witness = game.Place(payer, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("White mana witness", "{G}", 3, 3).WithSubtypes(CardSubtype.Elf)
                .WithAbility(new TapManaDef(Seq.Of("{W}"))).Build(), payer));
        var lord = game.Place(payer, new Creature("Elf lord", "", 1, 1));
        game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf, tappedOnly: true));
        source.ClearSummoningSickness();
        witness.ClearSummoningSickness();
        var request = TestPayments.Request(payer, "WGG");
        var context = game.Context(payer);
        var ferocious = source.Abilities.OfType<ManaAbility>()
            .Single(ability => ability.ManaGenerated == ManaCost.Parse("GG"));
        var order = new[] { witness.Ref, source.Ref };

        witness.GetEffectivePower().Should().Be(3);
        ferocious.CanActivate().Should().BeFalse();
        request.Proposal!.Activations.Select(use => use.Source).Should().Equal(order);
        var remote = new RemoteAgent(payer, id => id == source.InstanceId ? source : id == witness.InstanceId ? witness : null);
        var pending = remote.ChoosePaymentAsync(context, request);
        var proposed = remote.PendingPayload!.ManaPayment!.Proposal;
        proposed.Should().NotBeNull();
        proposed!.Activations.Select(use => use.PermanentId).Should().Equal(order.Select(reference => reference.CardId));
        proposed.Assignments.Should().HaveCount(3);
        remote.Submit(new ChooseManaCommand([], Plan: proposed) { PlayerId = payer.Id });
        request.Check(await pending.WaitAsync(HangGuard.Bound)).Should().BeNull();

        var bot = new BotPlayerAgent(payer, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 3842));
        var botAnswer = await bot.ChoosePaymentAsync(context, request);
        request.Check(botAnswer).Should().BeNull();
        var botPlan = botAnswer.Plan ?? request.Proposal;
        botPlan.Activations.Select(use => use.Source).Should().Equal(order);
        var payload = BotDecisionCodec.EncodePayment(PaymentAnswer.Of(botPlan), request);
        var replay = JsonSerializer.Deserialize<BotDecisionPayload>(JsonSerializer.Serialize(payload))!;
        var fork = SandboxGame.From(game.Players, new GameRandom(3842), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        fork.State.IsComplete.Should().BeTrue();
        using (fork.Driver.Open())
        {
            var forkPayer = fork.Game.Players.Single(player => player.Id == payer.Id);
            var forkContext = fork.Driver.ContextFor(forkPayer);
            var forkRequest = TestPayments.Request(forkPayer, "WGG");
            var decoded = BotDecisionCodec.DecodePayment(replay, forkContext, forkRequest);
            forkRequest.Check(decoded).Should().BeNull();
            var replayedPlan = decoded.Plan!;
            replayedPlan.Activations.Select(use => use.Source).Should().Equal(order);
            replayedPlan.Assignments.Select(assignment => assignment.Unit.Source)
                .Should().BeEquivalentTo([witness.Ref, source.Ref, source.Ref]);
            (await Payment.ExecuteAsync(forkRequest.Cost, replayedPlan, forkRequest.Context, forkContext)).Paid.Should().BeTrue();
            forkPayer.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(card => order.Contains(card.Ref)).Should().HaveCount(2).And.OnlyContain(card => card.IsTapped);
            forkPayer.ManaPool.IsEmpty.Should().BeTrue();
        }

        witness.IsTapped.Should().BeFalse();
        source.IsTapped.Should().BeFalse();
        game.SetAgent(payer, bot);
        var spell = game.Place(payer, "Loxodon Smiter", ZoneType.Hand);
        (await game.CastAsync(payer, spell)).Should().BeTrue();
        var spent = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top).ManaSpent;
        spent.From(witness.Ref).Should().Be(1);
        spent.From(source.Ref).Should().Be(2);
        payer.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public Task FanaticTestsTheSameThresholdWithFourGreen() =>
        OnlyLiveControlledCreaturePowerEnablesThePrintedActivation(Fanatic, "GGGG");

    [Fact]
    public async Task CauldronGrantsTheConditionAlongsideTheManaAbility()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, turn: 2);
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bearer.ClearSummoningSickness();
        var donor = game.Place(game.Bob, Whisperer, ZoneType.Graveyard);
        var cauldron = game.Place(game.Alice, "Agatha's Soul Cauldron");
        var exile = Assert.Single(cauldron.Abilities.OfType<ActivatedAbility>());
        game.Script(game.Alice).QueueTargets([donor]);
        game.Script(game.Alice).QueueTargets([bearer]);

        (await game.ActivateAsync(game.Alice, exile, donor)).Should().BeTrue();
        await game.ResolveAsync();

        donor.Zone.Should().Be(ZoneType.Exile);
        bearer.GetEffectivePower().Should().Be(3);
        var abilities = bearer.EffectiveAbilities.OfType<ManaAbility>().ToArray();
        abilities.Select(ability => ability.ManaGenerated).Should().BeEquivalentTo([ManaCost.Parse("G"), ManaCost.Parse("GG")]);
        var ferocious = abilities.Single(candidate => candidate.ManaGenerated == ManaCost.Parse("GG"));
        ferocious.Source.Should().BeSameAs(bearer);
        ferocious.CanActivate().Should().BeFalse();

        game.Place(game.Alice, "Shivan Dragon");
        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(bearer, ferocious));
        bearer.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.CanPay(ManaCost.Parse("GG")).Should().BeTrue();
    }
}
