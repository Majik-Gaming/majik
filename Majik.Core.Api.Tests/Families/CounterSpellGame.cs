using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the counter row: another player has spells on the stack, of the words' kind and not; exactly the
/// ones of the kind may be chosen, and the chosen one is countered and no other (CR 115.1a, 701.6a).</summary>
internal sealed partial class CounterSpellGame : BoardSpellGame
{
    // One card of each kind. Those of the first list need sorcery timing: Arrange gives each of them flash (CR 702.8a).
    private static readonly (string Name, string Mana)[] SorcerySpeed =
        [("Grizzly Bears", "1G"), ("Mind Stone", "2"), ("Glorious Anthem", "1WW"), ("Chaplain's Blessing", "W"), ("Craw Wurm", "4GG"), ("Walking Corpse", "1B")];

    private static readonly (string Name, string Mana)[] Instants = [("Shock", "R"), ("Aetherize", "3U"), ("Lightning Helix", "RW")];

    internal override string Row => "counter";
    internal override string Words => "counter target creature spell";
    internal override IEnumerable<string> OtherWords =>
    [
        "counter target spell unless its controller pays {1}. If they do, populate",
        "counter target activated ability from an artifact source",
        "counter target Spirit or Arcane spell",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        ArrangeCounter(game, casters[0], foe, words);

    internal static Board ArrangeCounter(TestGame game, Player caster, Player foe, string words)
    {
        var noun = words["counter target ".Length..].Split('.', 2)[0].Split(" unless ", 2)[0];
        var exiles = words.Contains("exile it instead", StringComparison.Ordinal);
        if (CounterAbilityGame.NamesAbilities(noun)) return CounterAbilityGame.Arrange(game, caster, foe, noun);
        var first = SorcerySpeed.FirstOrDefault(card => Is(card.Name, noun), SorcerySpeed[0]);
        game.SetTurn(foe);
        // Every kind is on the stack together, so that a spell the words don't name is there to be left out.
        var spells = new List<Spell>();
        foreach (var (name, mana) in SorcerySpeed.Except([first]).Prepend(first).Concat(Instants))
        {
            var card = game.Place(foe, name, ZoneType.Hand);
            if (!Instants.Contains((name, mana))) card.AddAbility(new KeywordAbility("Flash", card, foe));
            object[] targets = name is "Shock" or "Lightning Helix" ? [caster] : [];
            spells.Add(CannotBeCounteredGames.Cast(game, foe, card, mana, targets).GetAwaiter().GetResult());
        }

        var legal = spells.Where(spell => Is(spell.Card.Name, noun)).ToList();
        legal.Should().NotBeEmpty($"no sample spell is one that \"{words}\" names");
        if (words.Contains(" unless ", StringComparison.Ordinal)) game.Script(foe).QueueYesNo(false);
        var countered = game.Record<SpellCounteredEvent>();
        return new(() => string.Join(", ", countered.Where(e => e.Reason != SpellCounterReason.AllTargetsIllegal
                && e.CounteredSpell is Spell spell && spells.Contains(spell))
            .Select(e => Label((Spell)e.CounteredSpell, exiles))), exiles ? $"{legal[0].Card.Name}: Exile" : legal[0].Card.Name)
        {
            Chosen = [legal[0]], Named = [.. legal],
        };
    }

    private static string Label(Spell spell, bool exiles) => exiles ? $"{spell.Card.Name}: {spell.Card.Zone}" : spell.Card.Name;

    // CR 608.2b: the chosen spell is countered before this one resolves, so this one does nothing.
    internal override async Task CounteredThenCastAgain(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library, atLeast: 2);
        var (you, foe) = (game.Alice, game.Bob);
        game.SetTurn(you);
        var family = InstructionSpellInAGameTests.Family;
        var lines = family.LinesOf(name);
        var reading = lines.Single(line => InstructionSpellFamily.PartitionOf(line.Reading) == Row).Reading;
        var words = reading.Parameters["counter;".Length..];
        var board = Arrange(game, [you], foe, words);
        game.SetTurn(you);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        if (CascadeKeywordProofTests.ReadsCascade(row)) CascadeKeywordProofTests.DeclineOffers(game.Script(you));
        KeepStormTargets(game.Script(you), row);
        var face = FaceCast.Printing(row, PrintedLines.Of(row).Single(line => family.Read(row, line) == reading));
        var spell = game.Place(you, name, ZoneType.Hand);
        ScenarioKit.SupplyPrintedCastCosts(game, you, row);
        game.Script(you).QueueX(X);
        var mana = face.Half is null ? SpellLines.Mana(face.ManaCost) : FaceCast.PoolMana(face.ManaCost);
        game.AddMana(you, mana.Replace("X", new string('C', X), StringComparison.Ordinal));
        // CR 608.2b: decline optional targets in other paragraphs so the counter's target is the only one chosen.
        var script = game.Script(you);
        foreach (var line in lines.Where(line => line.Reading.Rest == reading.Rest))
        {
            if (line.Reading == reading) board.QueueTargets(script);
            else if (family.DefineSpell(line.Reading) is { } paragraph)
                foreach (var target in paragraph.Targets.Where(target => target.Min == 0))
                    script.QueueTargets([]);
        }
        (await face.CastAsync(game, you, spell)).Should().BeTrue($"{face.Name} is cast");
        if (board.Chosen[0] is Majik.Core.Stack.StackEntry)
            await ScenarioKit.Cast(game, foe, "Stifle", "U", board.Chosen[0]);
        else
            await ScenarioKit.Cast(game, foe, "Counterspell", "UU", board.Chosen[0]);
        await game.ResolveAsync();

        if (words.Contains("exile it instead", StringComparison.Ordinal))
            board.Observe().Should().Be($"{((Spell)board.Chosen[0]).Card.Name}: Graveyard");
        else
            board.Observe().Should().Be(board.Expected, $"only the Counterspell countered it; {name} did not resolve");
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    [System.Text.RegularExpressions.GeneratedRegex(
        @"[Cc]ounter target (?<noun>[^.;]*?spell(?: with mana value (?:\d+|X)(?: or less| or greater)?)?)")]
    private static partial System.Text.RegularExpressions.Regex Countering();

    /// <summary>For a card game whose card counters a spell: <paramref name="foe"/> casts one of the words' kind, which the
    /// card can target. Null when the printed text counters no spell.</summary>
    internal static Spell? Offer(TestGame game, Player caster, Player foe, string? printed)
    {
        var match = Countering().Match(printed ?? "");
        if (!match.Success) return null;
        var noun = match.Groups["noun"].Value;
        var (name, mana) = WitnessFor(noun)
            ?? throw new InvalidOperationException($"No sample spell is one that \"{noun}\" names.");
        var sorcery = SorcerySpeed.Any(card => card.Name == name);
        if (sorcery) game.SetTurn(foe);
        var card = game.Place(foe, name, ZoneType.Hand);
        object[] targets = name is "Shock" or "Lightning Helix" ? [caster] : [];
        var spell = CannotBeCounteredGames.Cast(game, foe, card, mana, targets).GetAwaiter().GetResult();
        if (sorcery) game.SetTurn(caster);
        return spell;
    }

    internal static string? WitnessForPrinted(string printed) => Countering().Match(printed) is { Success: true } match
        ? WitnessFor(match.Groups["noun"].Value)?.Name : null;

    private static (string Name, string Mana)? WitnessFor(string noun)
    {
        foreach (var card in Instants.Concat(SorcerySpeed))
            if (Is(card.Name, noun)) return card;
        return null;
    }

    internal static bool OffersCounterPayment(EffectDef? effect) => effect switch
    {
        EffectDef.MayPay { Who: Affected.StackTargetController, Otherwise: EffectDef.CounterSpell } => true,
        EffectDef.ThenForTargetController joined => OffersCounterPayment(joined.First),
        EffectDef.Modal modal => modal.Modes.Any(mode => OffersCounterPayment(mode.Effect)),
        EffectDef.Sequence sequence => sequence.Steps.Any(OffersCounterPayment),
        _ => false,
    };

    // Whether the printed card is of the words' kind, from its type line, mana cost and colours (CR 105.2, 202.3, 205.2a).
    internal static bool Is(string name, string noun)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var kind = noun[..noun.IndexOf("spell", StringComparison.Ordinal)].Trim();
        var colors = "WUBRG".Where(letter => card.ManaCost!.Contains(letter, StringComparison.Ordinal)).ToList();
        var value = System.Text.RegularExpressions.Regex.Match(noun, @"mana value (\d+|X)( or less| or greater)?");
        if (value.Success)
        {
            var n = value.Groups[1].Value == "X" ? X : int.Parse(value.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            var of = Majik.Core.ValueObjects.ManaCost.Parse(card.ManaCost!).TotalValue;
            if (!(value.Groups[2].Value switch { " or less" => of <= n, " or greater" => of >= n, _ => of == n })) return false;
        }

        if (kind.Length == 0) return true;
        if (kind == "multicolored") return colors.Count > 1;
        if (kind == "colorless") return colors.Count == 0;
        string[] words = kind.Split([" or ", ", or ", ", "], StringSplitOptions.RemoveEmptyEntries);
        var named = new[] { ("white", 'W'), ("blue", 'U'), ("black", 'B'), ("red", 'R'), ("green", 'G') };
        // "noncreature", "nonblue": not of the type, or not of the colour.
        if (kind.StartsWith("non", StringComparison.Ordinal))
            return named.FirstOrDefault(c => c.Item1 == kind[3..]) is { Item1: not null } not
                ? !colors.Contains(not.Item2) : !card.TypeLine.Contains(kind[3..], StringComparison.OrdinalIgnoreCase);
        var color = named.Where(c => words.Contains(c.Item1)).Select(c => c.Item2).ToList();
        if (color.Count > 0) return color.Any(colors.Contains);
        // "blue instant": a colour and a type, both.
        if (named.FirstOrDefault(c => kind.StartsWith(c.Item1 + " ", StringComparison.Ordinal)) is { Item1: { } first } one)
            return colors.Contains(one.Item2) && kind[(first.Length + 1)..].Split(" or ", StringSplitOptions.None)
                .Any(type => card.TypeLine.Contains(type, StringComparison.OrdinalIgnoreCase));
        return words.Any(word => card.TypeLine.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}
