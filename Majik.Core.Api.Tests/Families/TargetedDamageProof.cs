using System.Globalization;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="TargetedDamageFamily"/> (#6121; line-shape proof design 4.5): an instant whose only instruction is the
/// reading's damage is cast at a creature of another seat and resolves. It deals exactly the printed number of damage once, to
/// the creature it was aimed at and to nothing else, noncombat and from the spell itself (CR 115.1a, 120.1, 120.2, 120.3e). The
/// creature has toughness 8: it keeps what is marked unless the amount is lethal (CR 704.5g). Nothing happens as the spell is
/// cast (CR 608.2). The card is the smallest frame that holds the reading: the spell the family's own definition form gives
/// (<see cref="TargetedDamageFamily.DefineSpell"/>), so the proof plays what the generator writes.
/// </summary>
/// <remarks>
/// A reading names the printed source, so each distinct card name is a reading of its own. A face's reading also carries the
/// face label. The mutants change the amount, the target key, the frame, the source and the label one at a time; each is a
/// line the family does not read or a game that fails the original reading's check.
/// </remarks>
public sealed class TargetedDamageProof : WholeLineProof<TargetedDamageFamily>
{
    internal const string Fixture = "Damage Fixture";
    internal const int VictimToughness = 8;
    private const string Original = "original";

    internal static bool IsCombat(LineReading node) =>
        node.Parameters.EndsWith(";" + TargetedDamageFamily.CombatCreature, StringComparison.Ordinal);

    public override string PartitionOf(LineReading node) => IsCombat(node)
        ? TargetedDamageFamily.CombatSpellPartition : TargetedDamageFamily.SpellFrame;

    /// <summary>The card that prints the line as its own paragraph (or, for a face, as the face's), named as the reading names
    /// its source: the render is read back from it.</summary>
    protected override CardEntity Host(LineReading node)
    {
        var text = Family.TryRender(node) ?? "";
        if (node.Rest is not { } label)
            return new CardEntity { Name = node.Self ?? Fixture, TypeLine = "Instant", Layout = "normal", ManaCost = "{R}", OracleText = text };
        return new CardEntity
        {
            Name = $"{label} // Other Half",
            TypeLine = "Instant // Sorcery",
            Layout = "split",
            ManaCost = "{R} // {R}",
            Faces = [new(label, "{R}", "Instant", text[(label.Length + 2)..]), new("Other Half", "{R}", "Sorcery", "")],
        };
    }

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts[Original] = node;
        var victim = (Permanent)scene.Game.Place(scene.Game.Bob, "Wall of Stone");
        scene.Facts["victim"] = victim;
        scene.Facts["bystander"] = scene.Game.Place(scene.You, "Wall of Stone");
        if (IsCombat(node)) scene.Facts["attacker"] = TargetedDamageSpellGame.PutInCombat(scene.Game, victim, blocker: true, scene.You);
    }

    internal static int AmountOf(LineReading node) => int.Parse(node.Parameters.Split(';')[1], CultureInfo.InvariantCulture);

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        // The frame is the original reading's card: a reading of another source or face is another line, not this one.
        var original = (LineReading)scene.Facts[Original]!;
        if (node.Self != original.Self || node.Rest != original.Rest)
            throw new NotSupportedException($"The line {Family.TryRender(node)} is not the printed line of {original.Self}.");
        var definition = CardDefinition.Instant(Fixture, "{R}");
        if (!omitLine) definition.WithSpell(Family.DefineSpell(node)!);
        var spell = game.Place(you, (Card)DefinitionBuild.Build(definition.Build(), you), ZoneType.Hand);
        game.AddMana(you, "{R}");
        var hits = game.Record<DamageDealtEvent>();
        scene.Facts["hits"] = hits;
        scene.Facts["spell"] = spell;

        (await game.CastAsync(you, spell, scene.Facts["victim"]!)).Should().BeTrue("the fixture instant is cast at a creature");
        hits.Should().BeEmpty("nothing is dealt until the spell resolves (CR 608.2)");
        var request = game.Script(you).TargetRequestsSeen.Should().ContainSingle().Subject;
        (request.MinTargets, request.MaxTargets).Should().Be((1, 1));
        request.Description.Should().Be(IsCombat(original) ? "target attacking or blocking creature" : "target creature");
        request.LegalCandidates.Should().BeEquivalentTo(new[] { scene.Facts["victim"],
            scene.Facts[IsCombat(original) ? "attacker" : "bystander"] });
        scene.Facts["source"] = spell.Ref;
        scene.Facts["target"] = ((Permanent)scene.Facts["victim"]!).Ref;
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        // The expectation is the original reading's, whatever was played in its place.
        var amount = AmountOf((LineReading)scene.Facts[Original]!);
        var victim = (Permanent)scene.Facts["victim"]!;
        var bystander = (Permanent)scene.Facts["bystander"]!;
        var spell = (ICard)scene.Facts["spell"]!;
        var history = scene.Game.Services.TurnState;

        var hit = ((List<DamageDealtEvent>)scene.Facts["hits"]!).Should().ContainSingle("the spell deals its damage once").Subject;
        (hit.SourceCard, hit.TargetCard, hit.Amount, hit.DamageType).Should().Be((spell, victim, amount, DamageType.Spell));
        history.DamageCount.Should().Be(1);
        history.WasDealtDamageBy((ObjectRef)scene.Facts["target"]!, (ObjectRef)scene.Facts["source"]!, combat: false)
            .Should().BeTrue("the turn records one noncombat hit from the spell");
        if (amount >= VictimToughness) victim.Zone.Should().Be(ZoneType.Graveyard, "lethal damage destroys it (CR 704.5g)");
        else (victim.Zone, victim.MarkedDamage).Should().Be((ZoneType.Battlefield, amount), "the damage stays marked (CR 120.3e)");
        bystander.MarkedDamage.Should().Be(0);
        after[0].Graveyard.Should().Contain(Fixture, "the spell is put into its owner's graveyard as it finishes (CR 608.2n)");
        foreach (var seat in Enumerable.Range(0, after.Seats.Count)) after[seat].Life.Should().Be(before[seat].Life, "no player is dealt damage");
    }

    /// <summary>The amount one more and one fewer, and the spellings the family does not read: each is a different line, or none,
    /// that the reading's own amount does not pass.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var amount = AmountOf(node);
        LineReading With(string parameters) => node with { Parameters = parameters };
        var targetKind = node.Parameters.Split(';')[2];
        string Of(string amountText, string frame = TargetedDamageFamily.SpellFrame, string? target = null) =>
            $"{frame};{amountText};{target ?? targetKind}";
        yield return With(Of((amount + 1).ToString(CultureInfo.InvariantCulture)));
        yield return With(Of((amount - 1).ToString(CultureInfo.InvariantCulture)));
        yield return With(Of("0"));
        yield return With(Of("0" + amount.ToString(CultureInfo.InvariantCulture)));
        yield return With(Of("X"));
        yield return With(Of(amount.ToString(CultureInfo.InvariantCulture),
            target: IsCombat(node) ? "creature" : TargetedDamageFamily.CombatCreature));
        yield return With(Of(amount.ToString(CultureInfo.InvariantCulture), target: "any"));
        yield return With(Of(amount.ToString(CultureInfo.InvariantCulture), target: "player"));
        yield return With(Of(amount.ToString(CultureInfo.InvariantCulture), frame: "enters"));
        yield return With(Of(amount.ToString(CultureInfo.InvariantCulture)) + ";divided");
    }
}
