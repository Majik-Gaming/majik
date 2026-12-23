using System.Reflection;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.Api.Tests.DeckValidation;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every card whose spell several paragraphs make (<see cref="SpellParagraphs"/>), or one of
/// <see cref="InstructionSpellFamily"/>'s rows reads, plays in a player's game, one that refuses unproved cards, with every
/// printed line doing what it says, in printed order (CR 608.2c). The cards are found in the generated definitions, so a new
/// one is played without a new test, and a line this class cannot play fails.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class SpellParagraphsInAGameTests
{
    private const string DrawOne = "Draw a card.";
    private const string DrawX = "Draw X cards.";
    private const string Convoke = "Convoke";
    private const string DestroyEnchantments = "Destroy all enchantments.";
    private const string Shakes = "Shake the Foundations deals 1 damage to each creature without flying.";

    private static readonly IReadOnlyDictionary<string, SpellDef> Spells = typeof(DefinitionGenerator).Assembly.GetTypes()
        .Select(type => (Name: DefinitionGenerator.CardOfGenerated(type),
            Definition: type.GetProperty("Definition", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as CardDefinition))
        .Where(card => card.Name is not null && card.Definition?.Faces[0].Spell is { } spell
            && (SpellParagraphs.IsComposed(spell) || spell.Effect == new EffectDef.Draw(QuantityDef.AnnouncedX)))
        .ToDictionary(card => card.Name!, card => card.Definition!.Faces[0].Spell!, StringComparer.Ordinal);

    /// <summary>Whether the card's definition makes one spell of several paragraphs, which this class plays whole.</summary>
    internal static bool Composes(string card) => Spells.TryGetValue(card, out var spell) && SpellParagraphs.IsComposed(spell);

    public static TheoryData<string, int> Cards()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in Spells.Keys.Order(StringComparer.Ordinal))
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }
        return data;
    }

    private static IReadOnlyList<PrintedLine> Lines(string name) =>
        [.. PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!).Where(l => l.Number > 0)];

    private static CardEntity Row(string name) => EmbeddedCardRepository.Shared.GetByName(name)!;

    [Fact]
    public void TheCardsOfThisShapeAreFound() => Spells.Should().NotBeEmpty("a game over no card proves nothing");

    [Theory]
    [MemberData(nameof(Cards))]
    [Validates("Annihilate", 2)]
    [Validates("Aura Blast", 1)]
    [Validates("Aura Blast", 2)]
    [Validates("Bright Reprisal", 2)]
    [Validates("Execute", 2)]
    [Validates("Implode", 1)]
    [Validates("Implode", 2)]
    [Validates("Recover", 2)]
    [Validates("Second Thoughts", 2)]
    [Validates("Shake the Foundations", 2)]
    [Validates("Slay", 2)]
    [Validates("Slice in Twain", 1)]
    [Validates("Slice in Twain", 2)]
    [Validates("Smash", 1)]
    [Validates("Smash", 2)]
    [Validates("Tranquil Path", 2)]
    [Validates("True Love's Kiss", 2)]
    [Validates("Urborg Uprising", 2)]
    public async Task EveryPrintedLineHasItsEffect_InPrintedOrder(string name, int seats)
    {
        var lines = Lines(name).Select(line => line.Text).ToList();
        if (lines is [.. var first, DrawOne] && first is [var instruction]) await ActsThenDraws(name, instruction, seats);
        else if (lines is [DrawX]) await DrawsX(name, seats, convoke: false);
        else if (lines is [Convoke, DrawX]) await DrawsX(name, seats, convoke: true);
        else throw new InvalidOperationException($"{name} prints lines with no game here: {string.Join(" / ", lines)}");
    }

    private static TestGame Game(int seats, string name)
    {
        var deck = new[] { name, "Forest", "Forest", "Forest", "Forest", "Forest" };
        return new(alice: new(Deck: deck), carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null, playersGame: true);
    }

    private static Card InHand(TestGame game, string name)
    {
        var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == name);
        game.Place(game.Alice, card, ZoneType.Hand);
        return card;
    }

    // CR 608.2c: the instruction, then the draw. The state the instruction leaves is read as the card is drawn.
    private static async Task ActsThenDraws(string name, string instruction, int seats)
    {
        var row = Row(name);
        using var game = Game(seats, name);
        var you = game.Alice;
        var spell = InHand(game, name);
        var done = await Arrange(game, row, instruction);
        var drawn = game.Record<CardDrawnEvent>();
        var doneAtTheDraw = new List<bool>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => doneAtTheDraw.Add(done.Check()));
        game.AddMana(you, SpellLines.Mana(row.ManaCost));
        game.Script(you).QueueTargets(done.Targets);

        (await game.CastAsync(you, spell)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        if (done.Offered is { } offered)
            game.Script(you).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should()
                .BeEquivalentTo(offered, "exactly what the words name may be chosen (CR 115.1)");
        drawn.Should().BeEmpty("nothing is done until the spell resolves");
        await game.ResolveAsync();

        done.Check().Should().BeTrue($"{instruction} is done");
        done.Finished?.Invoke();
        drawn.Should().ContainSingle().Which.Player.Should().BeSameAs(you);
        doneAtTheDraw.Should().Equal([true], "the lines are followed in printed order");
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    private sealed record Arranged(List<object> Targets, IReadOnlyList<object>? Offered, Func<bool> Check, Action? Finished = null);

    private static async Task<Arranged> Arrange(TestGame game, CardEntity row, string instruction)
    {
        var you = game.Alice;
        if (instruction == DestroyEnchantments)
        {
            game.SetTurn(you);
            var enchantments = game.Players.Select(p => (Permanent)game.Place(p, "Glorious Anthem")).ToList();
            var bears = game.Place(game.Players[^1], "Grizzly Bears");
            return new([], null, () => enchantments.All(e => e.Zone == ZoneType.Graveyard),
                () => bears.Zone.Should().Be(ZoneType.Battlefield, "only enchantments are destroyed"));
        }

        if (instruction == Shakes)
        {
            game.SetTurn(you);
            var ground = game.Players.Select(p => (Permanent)game.Place(p, "Hill Giant")).ToList();
            var fliers = game.Players.Select(p => (Permanent)game.Place(p, "Serra Angel")).ToList();
            var life = game.Players.Select(p => p.LifeTotal).ToList();
            return new([], null, () => ground.All(c => c.MarkedDamage == 1), () =>
            {
                fliers.Should().OnlyContain(c => c.MarkedDamage == 0);
                game.Players.Select(p => p.LifeTotal).Should().Equal(life);
            });
        }

        if (new GraveyardReturnSpellFamily().Read(row, instruction) is { } returned)
        {
            game.SetTurn(you);
            GraveyardReturnSpellGame.Stock(game);
            var (_, words) = GraveyardReturnSpellGame.Parts(returned);
            var named = GraveyardReturnSpellGame.Named(you, words);
            var picked = GraveyardReturnSpellGame.Pick(named, words);
            var others = GraveyardReturnSpellGame.Others(game, picked);
            return new([.. picked], [.. named], () => picked.All(c => c.Zone == ZoneType.Hand),
                () => GraveyardReturnSpellGame.Returned(picked, others, you, returned));
        }

        await TargetedRemovalSpellGame.Board(game, you, LineText.IsA(row, "Instant"));
        var removal = new TargetedRemovalSpellFamily().Read(row, instruction);
        var printed = instruction[(instruction.IndexOf(' ') + 1)..].Split('.')[0];
        var permanents = TargetedRemovalSpellGame.Named(game, you, printed);
        var target = TargetedRemovalSpellGame.Pick(permanents, you);
        var exiles = removal is not null && TargetedRemovalSpellFamily.PartitionOf(removal) == TargetedRemovalSpellFamily.Exiles;
        // "It can't be regenerated": the shield saves it from any other destruction.
        if (instruction.Contains("can't be regenerated", StringComparison.Ordinal)) target.AddRegenerationShield();
        var expected = exiles ? ZoneType.Exile : ZoneType.Graveyard;
        return new([target], [.. permanents], () => ((Card)target).Zone == expected || target.IsToken && target.Zone != ZoneType.Battlefield);
    }

    // CR 107.3a, 121.2: the announced X is drawn, one card at a time; CR 702.51a: convoke pays part of the cost.
    private static async Task DrawsX(string name, int seats, bool convoke)
    {
        var row = Row(name);
        foreach (var x in new[] { 0, 3 })
        {
            using var game = Game(seats, name);
            var you = game.Alice;
            game.SetTurn(you);
            var spell = InHand(game, name);
            var drawn = game.Record<CardDrawnEvent>();
            var mana = SpellLines.Mana(row.ManaCost).Replace("X", "", StringComparison.Ordinal);
            game.Script(you).QueueX(x);
            if (convoke)
            {
                // A blue creature pays one {U}: mana pays the rest of the cost and X.
                var helper = (Permanent)game.Place(you, "Merfolk of the Pearl Trident");
                game.AddMana(you, mana.Remove(mana.IndexOf('U'), 1) + new string('C', x));
                (await game.ActAsync(you, new Majik.Core.Players.Agents.PriorityAction.CastSpell(
                    spell, [], AdditionalCosts: [new ConvokeAdditionalCost(spell, [helper])]))).Should().BeTrue($"{name} is cast");
                helper.IsTapped.Should().BeTrue("it convoked");
            }
            else
            {
                game.AddMana(you, mana + new string('C', x));
                (await game.CastAsync(you, spell)).Should().BeTrue($"{name} is cast");
            }
            you.ManaPool.IsEmpty.Should().BeTrue("X was paid");
            drawn.Should().BeEmpty();
            await game.ResolveAsync();

            drawn.Should().HaveCount(x).And.OnlyContain(d => d.Player == you);
            spell.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    // CR 608.2b: with its only target illegal the spell does nothing at all, the draw included.
    [Theory]
    [InlineData("Slay", 2)]
    [InlineData("Recover", 4)]
    [InlineData("Smash", 2)]
    public async Task AnIllegalOnlyTarget_DrawsNothing(string name, int seats)
    {
        var row = Row(name);
        using var game = Game(seats, name);
        var you = game.Alice;
        var spell = InHand(game, name);
        var done = await Arrange(game, row, Lines(name)[0].Text);
        var drawn = game.Record<CardDrawnEvent>();
        game.AddMana(you, SpellLines.Mana(row.ManaCost));
        game.Script(you).QueueTargets(done.Targets);

        (await game.CastAsync(you, spell)).Should().BeTrue();
        var target = (Card)done.Targets.Should().ContainSingle().Subject;
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(target, target.Zone, ZoneType.Exile, target.Owner!);
        await game.ResolveAsync();

        drawn.Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 608.2b: of two targets one that left is skipped, the other returns and the draw happens; with none chosen only the draw.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(1, 4)]
    [InlineData(2, 2)]
    public async Task UrborgUprising_DoesWhatItStillCan(int gone, int seats)
    {
        const string name = "Urborg Uprising";
        using var game = Game(seats, name);
        var you = game.Alice;
        game.SetTurn(you);
        var spell = InHand(game, name);
        var creatures = new[] { "Grizzly Bears", "Hill Giant" }
            .Select(creature => (Card)game.Place(you, creature, ZoneType.Graveyard)).ToList();
        var drawn = game.Record<CardDrawnEvent>();
        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));
        game.Script(you).QueueTargets([.. creatures]);

        (await game.CastAsync(you, spell)).Should().BeTrue();
        using (game.Game.EnterScope())
            foreach (var card in creatures.Take(gone)) game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile, you);
        await game.ResolveAsync();

        creatures.Skip(gone).Should().OnlyContain(card => card.Zone == ZoneType.Hand);
        drawn.Should().HaveCount(gone == 2 ? 0 : 1, "a spell whose every target is illegal does nothing");
    }

    [Fact]
    public async Task UrborgUprising_WithNoTargetChosen_StillDraws()
    {
        const string name = "Urborg Uprising";
        using var game = Game(2, name);
        var you = game.Alice;
        game.SetTurn(you);
        var spell = InHand(game, name);
        var drawn = game.Record<CardDrawnEvent>();
        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));
        game.Script(you).QueueTargets([]);

        (await game.CastAsync(you, spell)).Should().BeTrue();
        await game.ResolveAsync();

        drawn.Should().ContainSingle();
    }
}
