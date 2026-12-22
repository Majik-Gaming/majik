using System.Globalization;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="LoyaltyLineFamily"/> (line-shape proof design 4.5): a planeswalker whose only ability is the
/// reading activates it. Its loyalty changes by the printed number and it makes the printed token.
/// </summary>
public sealed class LoyaltyLineProof : WholeLineProof<LoyaltyLineFamily>
{
    private const string Fixture = "Loyalty Fixture";
    private const string Walker = "walker";
    private const int Start = 7;

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Legendary Planeswalker — Fixture", Layout = "normal", ManaCost = "{0}",
        OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene) { }

    private LoyaltyAbilityDef Define(LineReading node) => (LoyaltyAbilityDef)Family.Define(node)!.Value.Single();

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var definition = CardDefinition.Planeswalker(Fixture, "{0}", Start);
        if (!omitLine) definition.WithAbility(Define(node));
        var walker = (Permanent)game.Place(you, DefinitionBuild.Build(definition.Build(), you));
        game.SetTurn(you);
        scene.Facts[Walker] = walker;
        if (omitLine) return;
        (await LoyaltyLineGame.Activate(game, you, walker, Define(node))).Should().BeTrue("the fixture walker activates it");
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var parts = node.Parameters.Split(';');
        var frame = Define(node);
        var walker = (Permanent)scene.Facts[Walker]!;
        walker.GetEffectiveLoyalty().Should().Be(Start + int.Parse(parts[0], CultureInfo.InvariantCulture));
        LoyaltyLineGame.IsPrintedToken(LoyaltyLineGame.Tokens(scene.You, frame).Should().ContainSingle().Which, frame);
    }

    /// <summary>Another loyalty change and another token, and the spellings the family does not write.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        var change = int.Parse(parts[0], CultureInfo.InvariantCulture);
        var token = (EffectDef.CreateCreatureTokens)Define(node).Effect;
        LineReading With(string loyalty, string words) => node with { Parameters = $"{loyalty};{words}" };
        string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
        string Words(int power, int toughness) =>
            parts[1].Replace($"{token.Power}/{token.Toughness}", $"{power}/{toughness}", StringComparison.Ordinal);

        yield return With(Number(change - 1), parts[1]);
        yield return With(Number(change + 1), parts[1]);
        yield return With("0" + parts[0], parts[1]);
        yield return With(parts[0], Words(token.Power + 1, token.Toughness));
        yield return With(parts[0], Words(token.Power, token.Toughness + 1));
        yield return With(parts[0], parts[1].Replace(token.Colors[0].ToString().ToLowerInvariant(), "black", StringComparison.Ordinal));
        yield return With(parts[0], parts[1].Replace(token.Subtypes[0].ToString(), "Cat", StringComparison.Ordinal));
        yield return With(parts[0], parts[1].Replace("create a ", "create two ", StringComparison.Ordinal) + "s");
        yield return With(parts[0], parts[1].Replace("create ", "Create ", StringComparison.Ordinal));
    }
}
