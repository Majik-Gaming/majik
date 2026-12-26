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

internal class ReturnTargetSpellGame : BoardSpellGame
{
    internal const string Partition = "return-target-spell";

    internal override string Row => Partition;
    internal override string Words => "return target spell to its owner's hand";
    internal override IEnumerable<string> OtherWords =>
    [
        "return target spell to your hand", "return target spell card to its owner's hand",
        "return it to its owner's hand",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var named = Cast(game, foe, "Shock", "R", casters[0]);
        var unrelated = Cast(game, foe, "Dark Ritual", "B");
        var copies = game.Record<SpellCopiedEvent>();
        var copying = words.StartsWith("copy ", StringComparison.Ordinal);
        if (copying)
            foreach (var caster in casters) game.Script(caster).OtherTargets = _ => [];
        List<object> offered = [named, unrelated];
        if (words.StartsWith("return target spell or ", StringComparison.Ordinal))
        {
            offered.Add(Put(game, foe, "Grizzly Bears"));
            var land = Put(game, foe, "Forest");
            if (words == "return target spell or permanent to its owner's hand") offered.Add(land);
        }
        return new(() => $"{named.Card.Zone} {unrelated.Card.Zone == ZoneType.Hand} "
            + string.Join(", ", copies.Select(copy => copy.Spell).OfType<Spell>()
                .Where(spell => spell.Card.Name is "Shock" or "Dark Ritual").Select(spell => spell.Card.Name)),
            copying ? "Hand False Shock" : "Hand False ")
        {
            Chosen = [named],
            Named = offered,
        };
    }

    internal override async Task CounteredThenCastAgain(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library, atLeast: 2);
        var original = Cast(game, game.Bob, "Shock", "R", game.Alice);
        Cast(game, game.Bob, "Dark Ritual", "B");
        var copies = game.Record<SpellCopiedEvent>();
        var mana = SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost);
        await ScenarioKit.Cast(game, game.Alice, name, mana, original);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        await game.ResolveAsync();

        copies.Should().BeEmpty();
        original.Card.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20);
    }

    private static Spell Cast(TestGame game, Player caster, string name, string mana, params object[] targets) =>
        CannotBeCounteredGames.Cast(game, caster, game.Place(caster, name, ZoneType.Hand), mana, targets).GetAwaiter().GetResult();
}

internal sealed class CopyThenReturnSpellGame : ReturnTargetSpellGame
{
    internal new const string Partition = "copy-then-return-spell";

    internal override string Row => Partition;
    internal override string Words => "copy target instant or sorcery spell, then return it to its owner's hand. You may choose new targets for the copy";
    internal override IEnumerable<string> OtherWords =>
    [
        "copy target instant or sorcery spell. return it to its owner's hand",
        "copy target instant or sorcery spell, then return target spell to its owner's hand",
        "copy target instant or sorcery spell, then return it to your hand",
    ];
}

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class ReturnTargetSpellProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Return = ReturnTargetSpellGame.Partition;
    private const string CopyReturn = CopyThenReturnSpellGame.Partition;

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Return)]
    public Task ReturnBaseline() => Baseline(Return);

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = CopyReturn)]
    public Task CopyReturnBaseline() => Baseline(CopyReturn);

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Return)]
    public Task ReturnControlChange() => Sweep(Return, Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = CopyReturn)]
    public Task CopyReturnControlChange() => Sweep(CopyReturn, Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Return)]
    public Task ReturnThreeSeats() => Sweep(Return, Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = CopyReturn)]
    public Task CopyReturnThreeSeats() => Sweep(CopyReturn, Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Return)]
    public Task ReturnCopy() => Sweep(Return, Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = CopyReturn)]
    public Task CopyReturnCopy() => Sweep(CopyReturn, Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Return)]
    public Task ReturnTargetGone() => Countered(Return);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = CopyReturn)]
    public Task CopyReturnTargetGone() => Countered(CopyReturn);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Return)]
    public Task ReturnReplacement() => Replacement(Return);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = CopyReturn)]
    public Task CopyReturnReplacement() => Replacement(CopyReturn);

    private static ReturnTargetSpellGame Game(string partition) => (ReturnTargetSpellGame)SpellRowGame.For(partition);

    private static Task Baseline(string partition) => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{partition};{Game(partition).Words}"));

    private Task Sweep(string partition, Variant variant) => new InstructionSpellProof().Sweep(partition, variant,
        (name, kind) => Game(partition).PlayCard(name, kind), output);

    private Task Countered(string partition) => new InstructionSpellProof().Sweep(partition, Variant.Plain,
        Game(partition).CounteredThenCastAgain, output);

    private Task Replacement(string partition) => new InstructionSpellProof().Sweep(partition, Variant.Plain,
        (name, variant) => Game(partition).Play(name, variant, 2, restInPeace: true), output);
}
