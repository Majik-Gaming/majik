using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="GraveyardReturnSpellFamily"/> (line-shape proof design 4.5): an instant whose only instruction is
/// the reading is cast over the graveyards of <see cref="GraveyardReturnSpellGame"/>.
/// </summary>
public sealed class GraveyardReturnSpellProof : WholeLineProof<GraveyardReturnSpellFamily>
{
    private const string Fixture = "Return Fixture";
    private const string Offered = "offered";
    private const string Picked = "picked";
    private const string Others = "others";

    public override string PartitionOf(LineReading node) => GraveyardReturnSpellFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Instant", Layout = "normal", ManaCost = CostOf(node), OracleText = Family.TryRender(node) ?? "",
    };

    private static string CostOf(LineReading node) =>
        GraveyardReturnSpellGame.AnnouncesX(GraveyardReturnSpellGame.Parts(node).Words) ? "{X}" : "{0}";

    public override void Arrange(LineReading node, Scene scene) => scene.Facts["printed face"] = node.Rest;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        if (!Equals(scene.Facts["printed face"], node.Rest))
            throw new NotSupportedException("The reading must identify the face played by this game.");
        var game = scene.Game;
        var you = scene.You;
        game.SetTurn(you);
        GraveyardReturnSpellGame.Stock(game);
        var (_, words) = GraveyardReturnSpellGame.Parts(node);
        var definition = CardDefinition.Instant(Fixture, omitLine ? "{0}" : CostOf(node));
        var spell = Family.DefineSpell(node) ?? throw new NotSupportedException("The reading has no definition.");
        if (!omitLine) definition.Spell(targets => targets.Target(spell.Targets[0]), spell.Effect);
        var card = game.Place(you, DefinitionBuild.Build(definition.Build(), you), ZoneType.Hand);
        game.Script(you).OtherTargets = request =>
        {
            var offered = request.LegalCandidates.OfType<Card>().ToList();
            scene.Facts[Offered] = offered;
            var picked = GraveyardReturnSpellGame.Pick(offered, words);
            scene.Facts[Picked] = picked;
            scene.Facts[Others] = GraveyardReturnSpellGame.Others(game, picked);
            return [.. picked];
        };
        if (!omitLine) GraveyardReturnSpellGame.FundX(game, you, words);
        (await game.CastAsync(you, card)).Should().BeTrue("the fixture instant is cast");
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var picked = scene.Facts.GetValueOrDefault(Picked) as List<Card>;
        picked.Should().NotBeNull("a target is asked for");
        var (_, words) = GraveyardReturnSpellGame.Parts(node);
        // What the words name before the spell resolved: what the graveyard holds, and the picks wherever they went.
        var named = GraveyardReturnSpellGame.Named(scene.You, words).Union(picked!).Where(c => c.Name != Fixture);
        ((List<Card>)scene.Facts[Offered]!).Should().BeEquivalentTo(named);
        picked.Should().HaveCount(Math.Min(3, Math.Min(GraveyardReturnSpellGame.Most(words), named.Count())));
        GraveyardReturnSpellGame.Returned(picked!, (List<Card>)scene.Facts[Others]!, scene.You, node);
    }

    /// <summary>The other destination, tapped the other way, one more or fewer card, the noun and the bound changed.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var (to, words) = GraveyardReturnSpellGame.Parts(node);
        LineReading With(string destination, string phrase) =>
            node with { Parameters = destination + ";" + phrase.Replace(",", " &", StringComparison.Ordinal) };
        var mutants = new List<LineReading>
        {
            With(to == GraveyardReturnSpellFamily.ToHand ? GraveyardReturnSpellFamily.ToBattlefield : GraveyardReturnSpellFamily.ToHand, words),
        };
        if (to == GraveyardReturnSpellFamily.ToBattlefield) mutants.Add(With("battlefield-tapped", words));
        if (to == GraveyardReturnSpellFamily.ToLibrary) mutants.Add(With("library-bottom", words));
        if (to == "library-bottom") mutants.Add(With(GraveyardReturnSpellFamily.ToLibrary, words));
        if (to == "battlefield-tapped") mutants.Add(With(GraveyardReturnSpellFamily.ToBattlefield, words));
        if (words.StartsWith("up to two ", StringComparison.Ordinal))
            mutants.Add(With(to, words.Replace("up to two ", "up to one ", StringComparison.Ordinal)
                .Replace(" cards", " card", StringComparison.Ordinal).Replace(" each", "", StringComparison.Ordinal)));
        if (words.StartsWith("target ", StringComparison.Ordinal))
            mutants.Add(With(to, words.Replace("target ", "up to two target ", StringComparison.Ordinal)
                .Replace(" card", " cards", StringComparison.Ordinal)));
        foreach (var (from, other) in new[] { ("creature", "artifact"), ("instant or sorcery", "creature"), ("permanent", "land"), (" card", " creature card"), ("3 or less", "1 or less"), ("2 or less", "1 or less"), ("6 or less", "1 or less") })
            if (words.Contains(from, StringComparison.Ordinal)) mutants.Add(With(to, words.Replace(from, other, StringComparison.Ordinal)));
        return mutants.Where(m => Family.TryRender(m) is not null);
    }
}
