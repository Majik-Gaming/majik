using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Xunit;
using Xunit.Abstractions;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.SpellTemplates;

/// <summary>
/// #3538 guard: a spell is bound fully, by its own definition or a template
/// that accounts for its whole text, or it is listed in
/// <see cref="PartialTemplateBinds"/> (kept castable, reported as partial),
/// or it is not castable. The list is shrink-only: no spell joins a group of it,
/// and a listed spell that is now bound fully must leave it.
/// </summary>
[Trait("Category", "Guard")]
public partial class PartialTemplateBindsTests(ITestOutputHelper output)
{
    private static readonly EmbeddedCardRepository Repo = new();

    // Shrink-only, compared with main by name (Ratchet), so that no count is checked in for two changes to edit.
    private const string ListFile = "Majik.Core/CardData/SpellTemplates/PartialTemplateBinds.List.cs";
    private const string KeptFile = "Majik.Core/CardData/SpellTemplates/PartialTemplateBinds.cs";
    private const string RetiredLossyFile = "Majik.Core.Tests/CardData/SpellTemplates/retired-lossy.tsv";

    private static IReadOnlySet<string> RetiredLossyBindings()
    {
        var text = Ratchet.Working.Read(RetiredLossyFile)
            ?? throw new InvalidOperationException($"Missing {RetiredLossyFile}.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in Ratchet.Rows(text))
            if (row is not [var name] || string.IsNullOrWhiteSpace(name) || name != name.Trim() || !names.Add(name))
                throw new InvalidOperationException($"{RetiredLossyFile}: expected one spell name per row, e.g. Basri's Aegis.");
        return names;
    }


    [GeneratedRegex(@"^\s*\[?@""[^""]+""(,|\] = new\()")]
    private static partial Regex Entry();

    [GeneratedRegex(@"@""(?<name>[^""]+)""")]
    private static partial Regex Quoted();

    private static string Between(string text, string from, string to)
    {
        var at = text.IndexOf(from, StringComparison.Ordinal);
        return text[at..text.IndexOf(to, at, StringComparison.Ordinal)];
    }

    // Each listed name under its group: a name new to a group is a rise.
    private static IReadOnlyDictionary<string, int> Listed(Ratchet.ITree tree)
    {
        var text = tree.Read(ListFile)!;
        return new[] { "Unimplemented =", "Implemented = new", "BuiltInDeck = new" }.SelectMany(group =>
                Between(text, group, group.StartsWith('U') ? "];" : "};").Split('\n')
                    .Where(line => Entry().IsMatch(line)).Select(line => Quoted().Match(line)).Select(match => $"{group.Split(' ')[0]}: {match.Groups["name"].Value}"))
            .CountBy(name => name).ToDictionary();
    }

    private static IReadOnlyDictionary<string, int> Kept(Ratchet.ITree tree) =>
        Quoted().Matches(Between(tree.Read(KeptFile)!, "KeepTemplate = new", "};"))
            .CountBy(match => match.Groups["name"].Value).ToDictionary();

    // The comparison with main is of the names read from the source, so those must be exactly the compiled ones: an
    // entry written another way, or one that is only a comment, would otherwise pass unread.
    private static void ReadFromTheSource(IReadOnlyDictionary<string, int> read, IEnumerable<string> compiled)
    {
        var names = compiled.ToHashSet(StringComparer.Ordinal);
        read.Where(entry => entry.Value != 1).Select(entry => entry.Key).Should().BeEmpty("each name is written once");
        names.Except(read.Keys).Should().BeEmpty("each entry is a verbatim string on a line of its own");
        read.Keys.Except(names).Should().BeEmpty("each name read from the source is in the list");
    }

    [Fact]
    [Trait("ReleaseCohort", "MAJIK_UPDATE_NOT_CASTABLE")]
    [Trait("ReleaseCohort", "MAJIK_UPDATE_PARTIAL_BINDS")]
    public void EverySpellBoundWithTextLeftOver_IsListed_AndEveryListedSpellStillIs()
    {
        // The services of a game: a template or builder that needs the stack,
        // the trigger manager or the replacement bus binds as it does in play.
        using var game = new TestGame();
        var caster = game.Alice;
        var services = game.Services;
        var factory = new ScryfallCardFactory(Repo, services.Replacements, services.Effects,
            services.Triggers, services.EventBus, services.Zones, services.Players);
        var partial = new List<string>();
        var notCastable = new List<string>();
        foreach (var e in Repo.Search(null, false, int.MaxValue))
        {
            if (RefreshedCards.IsRefused(e)) continue;
            var types = TypeLineParser.Parse(e.TypeLine).Types;
            if (!types.Contains(CardType.Instant) && !types.Contains(CardType.Sorcery)) continue;
            // A definition card's spell is its SpellDef: the lookup by name refuses it (DefinitionRoute).
            if (NamedCardFactory.DefinitionOf(e.Name) is not null) continue;
            ScryfallCardFactory.SpellDefinitionSource source;
            try { source = factory.LookupSpellDefinitionWithSource(e.Name, caster, _ => null!, services.Stack, factory.Create(e.Name, caster)).Source; }
            catch (ArgumentNullException) { continue; } // a factory needing a live game service; covered in a game
            if (source == ScryfallCardFactory.SpellDefinitionSource.PartialTemplate) partial.Add(e.Name);
            if (source == ScryfallCardFactory.SpellDefinitionSource.None) notCastable.Add(e.Name);
        }

        // #6236 retires the two substring restriction templates (its acceptance criteria).
        // These cards were already refused by the game's proof gate. They need a
        // second spell paragraph (#5399), discover, or two independent clauses (#6240).
        // The shuffle-redraw row retires the wheel template, which skipped shuffling and dropped these riders.
        // The one counter instruction retires the support template: these four dropped the sentence after the counters.
        // The chosen-source shield retires the template that dropped a target and red-source rider,
        // a delayed upkeep payment, and a reflexive damage-and-draw trigger, respectively.
        var retiredLossyBindings = RetiredLossyBindings();
        const string path = "Majik.Core.Tests/CardData/SpellTemplates/NotCastableSpells.txt";
        var lines = File.ReadAllLines(Path.Combine(Ratchet.RepoRoot(), path));
        var known = lines.Where(l => l.Length > 0 && !l.StartsWith('#')).ToHashSet(StringComparer.Ordinal);
        var newlyNotCastable = notCastable.Except(known).ToArray();
        foreach (var n in newlyNotCastable) output.WriteLine($"newly not castable: {n}");
        newlyNotCastable.Except(retiredLossyBindings).Should().BeEmpty(
            $"only the retired lossy binds may become uncastable. {RetiredLossyFile} takes one spell name per row, e.g. Basri's Aegis");
        if (Environment.GetEnvironmentVariable("MAJIK_UPDATE_NOT_CASTABLE") == "1")
        {
            var comments = lines.TakeWhile(line => line.StartsWith('#'));
            File.WriteAllLines(Path.Combine(Ratchet.RepoRoot(), path),
                comments.Concat(known.Concat(newlyNotCastable).Intersect(notCastable).Order(StringComparer.Ordinal)));
        }
        else
            newlyNotCastable.Should().BeEmpty("regenerate the list from the binder");

        var listed = PartialTemplateBinds.UnimplementedNames
            .Concat(PartialTemplateBinds.ImplementedCards.Keys)
            .Concat(PartialTemplateBinds.BuiltInDeckCards.Keys).ToList();
        var removed = listed.Except(partial).ToArray();
        foreach (var n in removed) output.WriteLine($"now bound fully or not at all: {n}");
        foreach (var n in partial.Except(listed)) output.WriteLine($"newly partial: {n}");
        if (Environment.GetEnvironmentVariable("MAJIK_UPDATE_PARTIAL_BINDS") == "1")
            PruneRepairedBindings(removed);
        else
            removed.Should().BeEmpty("a listed spell that is bound fully, or not at all, leaves the list (shrink-only)");
        partial.Except(listed).Should().BeEmpty("only a listed spell is bound by a template that drops part of its text");
    }

    private static void PruneRepairedBindings(string[] removed)
    {
        var names = removed.Select(name => $"@\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"").ToArray();
        Ratchet.Prune("Majik.Core/CardData/SpellTemplates/PartialTemplateBinds.List.cs",
            columns =>
            {
                var line = columns[0].Trim();
                return names.Any(name => line == name + "," || line.StartsWith($"[{name}] = new(", StringComparison.Ordinal));
            });
    }

    [Fact]
    public void TheListOnlyShrinks_AndEachGroupHoldsWhatItSays()
    {
        Ratchet.Rises("partial-binds", Listed).Should().BeEmpty("the lists only shrink: a listed spell is one main listed");
        ReadFromTheSource(Listed(Ratchet.Working), PartialTemplateBinds.UnimplementedNames.Select(n => $"Unimplemented: {n}")
            .Concat(PartialTemplateBinds.ImplementedCards.Keys.Select(n => $"Implemented: {n}"))
            .Concat(PartialTemplateBinds.BuiltInDeckCards.Keys.Select(n => $"BuiltInDeck: {n}")));

        // "Implemented" here is having a factory: since #4156 a card on this
        // list is not playable, so the pool's IsImplemented is false for all.
        static bool HasAFactory(string n) => Majik.Core.CardData.ImplementedCardNames.Contains(n)
            || (n.IndexOf(" // ", StringComparison.Ordinal) is var i and >= 0
                && Majik.Core.CardData.ImplementedCardNames.Contains(n[..i]));
        PartialTemplateBinds.UnimplementedNames.Where(HasAFactory)
            .Should().BeEmpty("group (a) holds template-only spells");
        PartialTemplateBinds.ImplementedCards.Keys.Concat(PartialTemplateBinds.BuiltInDeckCards.Keys)
            .Where(n => !HasAFactory(n)).Should().BeEmpty("groups (b) and (c) hold implemented cards");        PartialTemplateBinds.ImplementedCards.Values.Concat(PartialTemplateBinds.BuiltInDeckCards.Values)
            .Should().OnlyContain(b => b.Issue > 0 && b.DroppedText.Length > 0, "each names its dropped text and item");
    }

    /// <summary>An adapted builder bound outside a game (no services: a
    /// legality check, an inventory) gives no definition rather than
    /// throwing, so the next binding path is tried; in a game it gives one.</summary>
    [Fact]
    public void EveryAdaptedBuilder_WithoutTheServicesItNeeds_GivesNoDefinition_AndDoesNotThrow()
    {
        // A player whose game is not entered: no service is found for it.
        var caster = GameBuilder.BuildDetached("Alice").Players[0];
        var thrown = new List<string>();
        foreach (var name in NamedSpellDefinitions.AdaptedNames)
        {
            if (Repo.GetByName(name) is not { } entity) continue;
            NamedSpellDefinitions.TryGetAdapted(name, out var build).Should().BeTrue();
            try { build(new SpellBindContext(entity, caster, _ => null!, null, null)); }
            catch (Exception ex) { thrown.Add($"{name}: {ex.GetType().Name}"); }
        }
        thrown.Should().BeEmpty();
    }

    /// <summary>The damage spells that keep their template until #3991 each
    /// have an adapted builder to move to, and only those keep it.</summary>
    [Fact]
    public void EverySpellKeepingItsTemplate_HasABuilderToMoveTo()
    {
        var kept = PartialTemplateBinds.KeepingTheirTemplate.ToList();
        kept.Should().OnlyContain(n => PartialTemplateBinds.ImplementedCards.ContainsKey(n) || PartialTemplateBinds.BuiltInDeckCards.ContainsKey(n),
            "a spell keeping its template is a listed partial bind");

        Ratchet.Rises("partial-binds-kept", Kept).Should().BeEmpty("a spell only leaves for its builder");
        ReadFromTheSource(Kept(Ratchet.Working), kept);
        kept.Where(n => !NamedSpellDefinitions.TryGetAdapted(n, out _))
            .Should().BeEmpty("a spell keeps its template only while its own builder bypasses the bus");
        kept.Should().OnlyContain(n => PartialTemplateBinds.KeepsItsTemplate(n));
    }
}
