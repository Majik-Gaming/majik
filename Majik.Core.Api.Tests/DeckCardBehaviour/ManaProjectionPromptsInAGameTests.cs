using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class ManaProjectionPromptsInAGameTests
{
    [Theory]
    [InlineData(ZoneType.Hand, "Grizzly Bears", false)]
    [InlineData(ZoneType.Hand, "Tarmogoyf", false)]
    [InlineData(ZoneType.Library, "Grizzly Bears", false)]
    [InlineData(ZoneType.Library, "Tarmogoyf", false)]
    [InlineData(ZoneType.Hand, "Grizzly Bears", true)]
    [InlineData(ZoneType.Hand, "Tarmogoyf", true)]
    [InlineData(ZoneType.Library, "Grizzly Bears", true)]
    [InlineData(ZoneType.Library, "Tarmogoyf", true)]
    public async Task AnOpponentsHiddenCardDoesNotChangeThePaymentOffer(ZoneType zone, string hidden, bool keywordRead)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Shivan Dragon");
        var privateCard = game.Place(game.Bob, hidden, zone);
        var filter = ObjectFilter.Is(CardType.Creature)
            & (keywordRead ? ObjectFilter.HasKeyword("Flying") : ObjectFilter.PowerAtLeast(4));
        var first = Gate("First source");
        var second = Gate("Second source");

        var view = await PayThroughRemote(game, "BB", first, second);

        view.PayableSources.Should().NotContain(source => source.PermanentId == privateCard.InstanceId);
        privateCard.Zone.Should().Be(zone);

        Permanent Gate(string name)
        {
            var source = game.Place(game.Alice, new Artifact(name, ""));
            var mana = new ManaAbility(source, game.Alice, ManaCost.Parse("B"), ManaRead.Controls(source, filter));
            source.AddAbility(mana);
            mana.CanActivate().Should().BeTrue();
            return source;
        }
    }

    [Theory]
    [InlineData("animation")]
    [InlineData("control")]
    [InlineData("rules")]
    public async Task AnUnrelatedLegacyExtensionDoesNotRemoveIndependentForests(string extension)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        if (extension == "animation")
        {
            var kaito = game.Enter(game.Alice, KaitoBaneOfNightmaresFactory.Create(game.Alice, null, game.Services.Effects, () => true));
            CountersService.Add(kaito, CounterType.Loyalty);
            kaito.IsEffectivelyCreature().Should().BeTrue();
            game.Enter(game.Bob, DryadOfTheIlysianGroveFactory.Create(game.Bob, game.Services.Effects, game.Services.EventBus));
        }
        else if (extension == "control")
        {
            var keeper = game.Place(game.Bob, "Sower of Temptation");
            var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            game.Services.Effects.Register(ControlEffects.GainWhile(bears, game.Bob, keeper,
                new DurationDef.Conditional(Seq.Of(new DurationCondition(DurationObject.Source, DurationState.ControlledByYou)))));
            bears.Controller.Should().BeSameAs(game.Bob);
        }
        else
        {
            game.Enter(game.Bob, LeoninArbiterFactory.Create(game.Bob, game.Services.Effects));
            game.Enter(game.Bob, DryadOfTheIlysianGroveFactory.Create(game.Bob, game.Services.Effects, game.Services.EventBus));
        }
        var first = (Permanent)game.Place(game.Alice, "Forest");
        var second = (Permanent)game.Place(game.Alice, "Forest");

        await PayThroughRemote(game, "GG", first, second);
    }

    private static async Task<ManaPaymentViewDto> PayThroughRemote(TestGame game, string mana, params Permanent[] sources)
    {
        var agent = new RemoteAgent(game.Alice, id => game.Players.SelectMany(p => p.Zones.Battlefield.CardsView)
            .SingleOrDefault(card => card.InstanceId == id));
        ManaPaymentViewDto? view = null;
        agent.PromptRaised = (_, payload, _) => view = payload?.ManaPayment;
        var request = TestPayments.Request(game.Alice, mana);
        var pending = agent.ChoosePaymentAsync(game.Context(), request);
        view.Should().NotBeNull();
        view!.AutoPayAvailable.Should().BeTrue();
        view.Proposal.Should().NotBeNull();
        view.PayableSources!.Select(source => source.PermanentId).Should().BeEquivalentTo(sources.Select(s => s.InstanceId));
        var ordered = Payment.PlanWith(request.Cost, request.Context, sources.Select(s => ManaAbilityUse.Of(s, 0)).ToArray());
        Payment.Validate(request.Cost, ordered, request.Context).IsValid.Should().BeTrue();

        agent.Submit(new ChooseManaCommand(sources.Select(s => s.InstanceId).ToArray()) { PlayerId = game.Alice.Id });
        var answer = await pending.WaitAsync(HangGuard.Bound);
        (await Payment.ExecuteAsync(request.Cost, answer.Plan!, request.Context, game.Context())).Paid.Should().BeTrue();
        sources.Should().OnlyContain(source => source.IsTapped);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        return view;
    }
}
