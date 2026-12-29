using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticGroupCostTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void GuardedGroupVisitsEachRecipientOncePerSource(int sources)
    {
        using var game = new TestGame();
        var subject = ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl;
        var guard = new ObjectFilter.SourceMatches(ObjectFilter.DuringYourTurn);
        var selector = (ZoneSelector)Selector.Permanents(guard & subject);
        var bonus = new AbilityDef.Static(ContinuousEffectDef.Of(selector, new LayerPart.PtModify(PtFormula.Of(1, 1))));
        var cards = new Permanent[sources];
        for (var i = 0; i < sources; i++)
        {
            var definition = CardDefinition.Creature($"Fixture group source {i}", "{1}", 2, 2).WithAbility(bonus).Build();
            cards[i] = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        }
        game.SetTurn(game.Alice);
        using var scope = game.Game.EnterScope();
        var fingerprint = Fingerprint();
        fingerprint.Should().Be(sources * (2 + sources));
        var measured = fingerprint;
        AllocationMeasurement.MeasureBytes(() => measured = Fingerprint()).AtMost(0);
        measured.Should().Be(fingerprint);
        if (sources == 0) AllocationMeasurement.MeasureBytes(() => StaticCombatPolicy.For(game.Alice)).AtMost(0);

        var capture = LegacyBoard.CaptureForCombat(game.Game);
        var layered = LayerEngine.Compute(capture.Board, capture.Effects, out var work);
        layered.Objects.Sum(row => row.Now.Power ?? 0).Should().Be(fingerprint);
        work.TrialApplications.Should().Be(0);

        var view = new CharacteristicsView(capture.Board, capture.Board.Objects.Select(row => row.Printed).ToArray(), countsReads: true);
        var outputs = 0;
        foreach (var card in cards)
            outputs += selector.Select(new EffectScope(view, card.Ref, game.Alice.Ref)).Count;
        outputs.Should().Be(sources * sources);
        view.Reads.Should().Be(sources + outputs, "each source guard reads one row and each recipient is checked once");
        output.WriteLine($"Sources {sources}, outputs {outputs}, row reads {view.Reads}, trials {work.TrialApplications}.");

        int Fingerprint()
        {
            var power = 0;
            foreach (var card in cards) power += card.GetEffectivePower();
            return power;
        }
    }
}
