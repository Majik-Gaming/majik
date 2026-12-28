using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DiscardReflexiveInAGameTests
{
    [Theory]
    [InlineData("Fire // Ice", 4, false)]
    [InlineData("Fire // Ice", 4, true)]
    [InlineData("Stonecoil Serpent", 0, true)]
    public async Task ATriggerReadsTheDiscardedObjectsManaValue(string name, int amount, bool movedAgain)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
            carol: new(), dave: new());
        var frame = new TriggeredAbilityDef(new TriggerDef.Reflexive(),
            new EffectDef.MillTarget(new Affected.Target(0), new QuantityDef.DiscardedCardManaValue()),
            Seq.Of(TargetSpec.Player()));
        var effect = new EffectDef.WhenYouDo(new EffectDef.Discard(1), new ActionResultCondition(), frame);
        var definition = CardDefinition.Artifact("Discard value fixture", "{0}")
            .WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default, effect, TimingDef.AnyTime));
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        var discard = game.Place(game.Alice, name, ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await ResolveActivation(game);
        await CounterAbilityGame.PutPending(game, game.Alice);

        if (movedAgain)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(discard, ZoneType.Graveyard, ZoneType.Hand, game.Alice);
        }
        await game.ResolveAsync();

        game.Bob.Zones.Graveyard.CardsView.Select(card => card.Name).Should().BeEquivalentTo(ScenarioKit.Library.Take(amount));
        game.Bob.Zones.Library.Count.Should().Be(ScenarioKit.Library.Length - amount);
    }
}
