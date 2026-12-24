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
/// or it is not castable. The list is shrink-only: its counts only go down,
/// and a listed spell that is now bound fully must leave it.
/// </summary>
[Trait("Category", "Guard")]
public class PartialTemplateBindsTests(ITestOutputHelper output)
{
    private static readonly EmbeddedCardRepository Repo = new();

    // Shrink-only: lower these as spells leave the list; never raise them.
    // #4730: 32 pump and keyword-grant spells are bound fully now that the
    // templates read "you control" and "and gains <keywords>" (-32).
    // Owner decision, 2026-12-07 (#4839): the spells whose template drops a
    // run of words the stronger whole-text check finds ("up to N" targets,
    // "X or Y" counter filters, composer riders) are refused, not kept bound
    // by an exemption (+45 here, +1 implemented: Life from the Loam). The one
    // rise the owner decided; from here the counts only go down again.
    // #4927: six two-sentence spells whose second sentence is "Amass [subtype] N."
    // are bound fully now that the sentence has its template (-6).
    // #4863: six spells whose other text is a hand keyword are bound fully (-6).
    // L5 (#4623): Buccaneer's Bravado is a definition now, bound by its own SpellDef, not by a template (-1).
    // #5650: the cost clause and the existing wipe template together bind two spells (-2).
    // #5988: proliferate and basic landcycling are bound alongside spell effects.
    // #6236: five spells leave after the two partial restriction templates are retired.
    // #6487: nine template-only spells now carry their printed combat target in a definition.
    // #6517 step 3: Explosive Vegetation, Migration Path and Seek the Horizon are definitions now (-3).
    // #6569: Fanatical Offering and Pirate's Pillage bind the whole draw and creation sentence (-2).
    // #3938: the printed spell protection is bound separately from the resolution template (-8).
    // #6403: Ram Through carries its trample-excess instruction in a definition (-1).
    // Arcane Epiphany has a generated definition for its reduction and draw (-1).
    // Shamanic Revelation has a definition for both ordered paragraphs (-1).
    // Pounce and Go for Blood declare their two-target fight (-2).
    // Voyage Home and Lens Flare have a generated definition (-2).
    // Execute, Slay and True Love's Kiss declare their definition of both ordered paragraphs (-3).
    // #4625 flashback: Strangling Soot has a generated definition (-1).
    // The spell rows: Djeru's Renunciation, Downpour, Galestrike, Repel the Darkness and Terashi's Cry have one too (-5).
    // Plague Wind and Shatterstorm are read whole by the group removal families (-2).
    // The kicked spell row: nine kicker spells are definitions now (-9).
    // Secret Rendezvous has a generated definition (-1).
    private const int UnimplementedCount = 2202;
    // #4006: Elspeth's Smite, Lava Coil, Magma Spray, Pillar of Flame,
    // Scorching Dragonfire and Torch the Tower declare their definition (their
    // exile rider on the game's bus); their damage takes #3991's funnel (-6).
    // #4195: Browbeat and Risk Factor move to their adapted builders, which
    // ask the "may" the template dropped (-2).
    // #5651: Of One Mind and Pearl of Wisdom account for their printed reductions (-2).
    // #6569: the same template completes Big Score and Unexpected Windfall (-2).
    // #6670: Explore is a complete definition now (-1).
    // Ancient Stirrings, Anticipate and Peer Through Depths are definitions now (-3).
    // Bloodchief's Thirst is a definition now (-1).
    private const int ImplementedCount = 57;
    // #6518: Damnation and Wrath of God are definitions now (-2).
    // #3938: Supreme Verdict binds its entire spell text (-1).
    // Stock Up is a definition now (-1).
    // Tear Asunder is a definition now (-1).
    private const int BuiltInDeckCount = 11;
    private const int KeptForTheBusCount = 36;

    [Fact]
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
        string[] retiredLossyBindings = ["Blow Your House Down", "Daring Discovery", "Enter the Enigma", "Seismic Shift"];
        const string path = "Majik.Core.Tests/CardData/SpellTemplates/NotCastableSpells.txt";
        var lines = File.ReadAllLines(Path.Combine(Ratchet.RepoRoot(), path));
        var known = lines.Where(l => l.Length > 0 && !l.StartsWith('#')).ToHashSet(StringComparer.Ordinal);
        var newlyNotCastable = notCastable.Except(known).ToArray();
        foreach (var n in newlyNotCastable) output.WriteLine($"newly not castable: {n}");
        newlyNotCastable.Except(retiredLossyBindings).Should().BeEmpty("no other castable spell may become uncastable");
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
        PartialTemplateBinds.UnimplementedNames.Count.Should().Be(UnimplementedCount, "lower the count when a spell leaves");
        PartialTemplateBinds.ImplementedCards.Count.Should().Be(ImplementedCount, "lower the count when a card leaves");
        PartialTemplateBinds.BuiltInDeckCards.Count.Should().Be(BuiltInDeckCount, "lower the count when a card leaves");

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

        kept.Should().HaveCount(KeptForTheBusCount, "lower the count when a spell moves to its builder");
        kept.Where(n => !NamedSpellDefinitions.TryGetAdapted(n, out _))
            .Should().BeEmpty("a spell keeps its template only while its own builder bypasses the bus");
        kept.Should().OnlyContain(n => PartialTemplateBinds.KeepsItsTemplate(n));
    }
}
