using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The target-copy row observes the cast object below the unrelated spell and each copy's controller (CR 707.10).</summary>
internal sealed class CopyTargetSpellGame : BoardSpellGame
{
    internal const string Partition = "copy-target-spell";

    internal override string Row => Partition;
    internal override string Words => "copy target instant or sorcery spell. You may choose new targets for the copy";
    internal override IEnumerable<string> OtherWords =>
    [
        "copy target spell", "copy target instant or sorcery spell twice",
        "copy target instant or sorcery spell, except that the copy is red. You may choose new targets for the copy",
        "copy target instant or sorcery spell. return it to its owner's hand",
    ];

    internal override async Task CounteredThenCastAgain(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library, atLeast: 2);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        var copied = game.Record<SpellCopiedEvent>();
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = InstructionSpellInAGameTests.Family.LinesOf(name).Single(found =>
            InstructionSpellFamily.PartitionOf(found.Reading) == Partition);
        var face = FaceCast.Printing(row, PrintedLines.Of(row)[line.Line]);
        game.AddMana(game.Alice, FaceCast.PoolMana(face.ManaCost));
        (await face.CastAsync(game, game.Alice, game.Place(game.Alice, name, ZoneType.Hand), original)).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        await game.ResolveAsync();

        copied.Should().BeEmpty();
        original.Card.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20);
    }

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var named = CannotBeCounteredGames.Cast(game, foe, game.Place(foe, "Shock", ZoneType.Hand), "R", casters[0])
            .GetAwaiter().GetResult();
        var unrelated = CannotBeCounteredGames.Cast(game, foe, game.Place(foe, "Opt", ZoneType.Hand), "U")
            .GetAwaiter().GetResult();
        var copies = game.Record<SpellCopiedEvent>();

        bool mayChoose = words.EndsWith("You may choose new targets for the copy", StringComparison.Ordinal);
        foreach (var caster in casters)
            game.Script(caster).OtherTargets = _ => mayChoose ? [game.Players.First(p => !ReferenceEquals(p, caster))] : [];

        string Result(Spell spell) =>
            $"{spell.Card.Name} controlled by {spell.Controller.Name} targets {spell.ChosenTargets.OfType<Player>().Single().Name}";
        var expected = casters.Reverse().Select(caster => $"Shock controlled by {caster.Name} targets "
            + (mayChoose ? game.Players.First(p => !ReferenceEquals(p, caster)).Name : casters[0].Name));
        return new(() => string.Join(", ", copies.Select(copy => copy.Spell).OfType<Spell>()
                .Where(spell => spell.Card.Name is "Shock" or "Opt").Select(Result)),
            string.Join(", ", expected))
        {
            Chosen = [named],
            Named = [named, unrelated],
        };
    }
}

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CopyTargetSpellProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = CopyTargetSpellGame.Partition;
    private static CopyTargetSpellGame Game => (CopyTargetSpellGame)SpellRowGame.For(Partition);
    private static InstructionSpellProof Proof() => new();

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task Baseline()
    {
        var proof = ProofRunner.For(Proof());
        await proof.Baseline(new LineReading(InstructionSpellFamily.FamilyName, $"{Partition};{Game.Words}"));
        await proof.Baseline(new LineReading(InstructionSpellFamily.FamilyName,
            $"{Partition};{BoundedSpellCopyInAGameTests.Instruction}"));
    }

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task ControlChange() => Proof().Sweep(Partition, Variant.ControlChange,
        (name, variant) => Game.PlayCard(name, variant), output);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task ThreeSeats() => Proof().Sweep(Partition, Variant.ThreeSeats,
        (name, variant) => Game.PlayCard(name, variant), output);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task Copy() => Proof().Sweep(Partition, Variant.Copy,
        (name, variant) => Game.PlayCard(name, variant), output);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public Task Countered() => Proof().Sweep(Partition, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public Task Replacement() => Proof().Sweep(Partition, Variant.Plain,
        (name, variant) => Game.Play(name, variant, 2, restInPeace: true), output);
}
