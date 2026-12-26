using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AdditionalTriggerFiringsProof : WholeLineProof<AdditionalTriggerFiringsFamily>
{
    protected override CardEntity Host(LineReading node) => new()
    {
        Name = "Fixture Rule", TypeLine = "Creature", OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        game.SetTurn(you);
        if (!omitLine)
            AdditionalTriggerFiringsInAGameTests.Synthetic(game, you, Family.Define(node)!.Value.ToArray());
        var kind = new CostSpellFilter.Either(new CostSpellFilter.Type(CardType.Instant),
            new CostSpellFilter.Type(CardType.Sorcery), UsesAnd: false);
        AdditionalTriggerFiringsInAGameTests.Synthetic(game, you,
            new TriggeredAbilityDef(new TriggerDef.SpellCastOrCopied(kind), new EffectDef.GainLife(new QuantityDef.Fixed(1))));
        var spell = await AdditionalTriggerFiringsInAGameTests.Cast(game, you, "Lightning Bolt", game.Players[^1]);
        AdditionalTriggerFiringsInAGameTests.Copy(game, spell, you);
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        Assert.Equal(before[0].Life + 4, after[0].Life);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "your creature cast" };
    }
}
