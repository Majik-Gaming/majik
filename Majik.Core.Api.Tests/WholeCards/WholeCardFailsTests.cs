using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>The kit can fail: for each kind of line it plays, a real card with that line's abilities taken off its
/// definition does not pass.</summary>
[Trait("Category", "Guard")]
public sealed class WholeCardFailsTests(ITestOutputHelper output)
{
    public static TheoryData<string> Families() => [.. WholeCards.LineGames.Keys.Order(StringComparer.Ordinal)];

    // More than enough to find a card whose definition holds the line.
    private const int MostTried = 12;

    private const string NotBuiltFromADefinition = "no card with this line, all of whose lines have a game, is built from a definition";

    // Families whose line no card of theirs can be built without, with the reason. Each is checked to be so.
    private static readonly Dictionary<string, string> NothingToRemove = new(StringComparer.Ordinal)
    {
        ["partner"] = "a deck-building rule the deck check reads from the printed text (CR 702.124a); "
            + "PartnerLinesInAGameTests changes the text",
        ["connive"] = NotBuiltFromADefinition,
    };

    [Theory, ExpectsContainedFault]
    [MemberData(nameof(Families))]
    public async Task ACardMissingTheLineFails(string family)
    {
        if (family == "partner") { await PartnerIsNotReadFromTheDefinition(); return; }
        var candidates = Candidates(family).Take(MostTried).ToList();
        if (family == SpellCannotBeCopiedFamily.FamilyName && candidates.Count == 0)
        {
            await SpellCannotBeCopiedInAGameTests.FixtureRejectsRemoval();
            return;
        }

        var reader = FamilyRegistry.LineFamily(family);
        if (candidates.Count == 0 && reader.ClaimsNoCardYet
            && FamilyRegistry.Audited.Single(audit => audit.Id == reader.Id).Proof is { SupportsLineRemoval: true } proof)
        {
            Assert.NotEmpty(proof.Cases);
            Assert.Empty(await FamilyAudit.RegisteredLineRemovals(reader.Id));
            return;
        }

        if (NothingToRemove.TryGetValue(family, out var reason))
            candidates.Should().BeEmpty($"{family} is excused because {reason}");

        if (candidates.Count == 0)
        {
            await ABuiltCardMissingAnAbilityFails(family);
            return;
        }

        var tried = new List<string>();
        foreach (var (of, candidate) in candidates)
        {
            // A card whose games do not pass as printed shows nothing by failing without a line.
            if ((await PlayWithout(candidate.Card, definition => definition)).Failure is { } unaltered)
            {
                tried.Add($"{candidate.Card}: fails unaltered: {unaltered.Message}");
                continue;
            }

            // The line's abilities as the family defines them: a card built without them must not pass.
            var (removed, failure) = await PlayWithout(candidate.Card, definition => Without(definition, of, candidate));
            if (removed)
            {
                failure.Should().BeOfType<WholeCardFailure>(
                    $"{candidate.Card} was built without line {candidate.Line} ({family})")
                    .Which.Message.Should().Contain(candidate.Card);
                // Without the line another line's game may be the first to notice (a creature of no size cannot
                // attack): go on until a card shows the line's own game noticing.
                if (Noticed(failure, family)) return;
                tried.Add($"{candidate.Card}: noticed by another game");
                continue;
            }

            // A family that cannot give the line's abilities (a hand-written definition): take off one at a time.
            foreach (var alteration in OneFewer(candidate.Card))
                if (Noticed((await PlayWithout(candidate.Card, alteration)).Failure, family)) return;
            tried.Add($"{candidate.Card}: no removal the line's game notices");
        }

        Assert.Fail($"{family}: no card shows its game failing without the line: {string.Join("; ", tried)}");
    }

    [Fact]
    public async Task ABlockingGrantOfACreatureIsMissed()
    {
        const string family = "creature-blocking-grant";
        var reader = FamilyRegistry.LineFamilies.Single(f => f.Name == family);
        var line = reader.LinesOf(reader.PlayedCards().Single()).Single();
        var play = () => WholeCards.LineGames[family].Play(line.Card, [line]);
        await play.Should().NotThrowAsync();

        // The family gives no abilities of its own: the grant is the definition's last ability.
        var removed = false;
        using var altered = DefinitionBuild.Altering(definition => definition.Name != line.Card ? definition
            : Replace(definition, face =>
            {
                face.Abilities[^1].Should().Be(CreatureBlockingGrantFamily.Frame());
                removed = true;
                return new FaceDef(face.Printed, new Seq<Layers.AbilityDef>(face.Abilities.SkipLast(1)), face.Spell);
            }));

        var failure = (await play.Should().ThrowAsync<Exception>()).Which;
        removed.Should().BeTrue($"the failure is the missing grant, not {failure.Message}");
    }

    [Fact]
    public async Task ACardWithALineOfAFamilyWithoutALineGameFails()
    {
        var card = CardRecords.All.Keys.Order(StringComparer.Ordinal)
            .First(name => CardImplementation.RefusalOf(name) is null
                && WholeCards.LinesOf(name).Any(l => l.Family is { } f && !WholeCards.LineGames.ContainsKey(f.Name)));

        var play = () => WholeCards.Play(card);

        (await play.Should().ThrowAsync<WholeCardFailure>()).Which.Message.Should().Contain(card)
            .And.Contain("no LineGame");
    }

    [Fact]
    public async Task ACardWithALineNothingProvesFails()
    {
        var card = CardRecords.All.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .First(pair => pair.Value.Lines.Any(l => l.Line > 0 && !l.IsProved)).Key;

        var play = () => WholeCards.Play(card);

        (await play.Should().ThrowAsync<WholeCardFailure>()).Which.Message.Should().Contain(card).And.Contain("nothing plays it");
    }

    [Fact]
    public async Task AGameThatBuildsNoCardFails()
    {
        var card = WholeCards.Cards[0];
        var nothing = new CardLineGame((_, _) => Task.CompletedTask);
        var games = WholeCards.LineGames.Keys.ToDictionary(name => name, IPlaysLine (_) => nothing, StringComparer.Ordinal);

        var play = () => WholeCards.Play(card, games);

        (await play.Should().ThrowAsync<WholeCardFailure>()).Which.Message.Should().Contain(card)
            .And.Contain("nothing was played");
    }

    // A card no definition builds: the line's ability is taken off the card as it is made. A family whose cards are all
    // spells without an ability, or that no played card has, has none to take off.
    private async Task ABuiltCardMissingAnAbilityFails(string family)
    {
        var tried = new List<string>();
        foreach (var card in WholeCards.Cards.Where(card => NamedCardFactory.DeclaredDefinitionOf(card) is null
            && WholeCards.LinesOf(card).Any(l => l.Family?.Name == family)))
        {
            var abilities = 0;
            await WholeCards.Play(card, WholeCards.LineGames, made => abilities = Math.Max(abilities, made.Abilities.Count()));
            for (var i = 0; i < abilities; i++)
            {
                var at = i;
                Exception? failure = null;
                try
                {
                    await WholeCards.Play(card, WholeCards.LineGames, made =>
                    {
                        if (made.Abilities.ElementAtOrDefault(at) is { } ability) made.RemoveAbility(ability);
                    });
                }
                catch (WholeCardFailure e) { failure = e; }
                if (Noticed(failure, family)) return;
            }

            if (abilities > 0) tried.Add(card);
            if (tried.Count == MostTried) break;
        }

        tried.Should().BeEmpty($"the game of {family} notices a card without one of its abilities");
        // No card was altered, so nothing was shown: that has to be a decision, not the family having lost its cards.
        NothingToRemove.Should().ContainKey(family,
            $"no card of {family} has an ability to take off; find why, or give the reason in {nameof(NothingToRemove)}");
    }

    private bool Noticed(Exception? failure, string family)
    {
        if (failure is not WholeCardFailure || !failure.Message.Contains($"({family})", StringComparison.Ordinal)) return false;
        output.WriteLine(failure.Message);
        return true;
    }

    private static async Task<(bool Removed, Exception? Failure)> PlayWithout(string card,
        Func<CardDefinition, CardDefinition> alter)
    {
        var removed = false;
        Exception? unmade = null;
        Exception? failure = null;
        using var altered = DefinitionBuild.Altering(definition =>
        {
            if (definition.Name != card) return definition;
            try
            {
                var without = alter(definition);
                removed |= !ReferenceEquals(without, definition);
                return without;
            }
            catch (Exception e)
            {
                unmade = e;
                throw;
            }
        });
        try { await WholeCards.Play(card); }
        catch (Exception e) { failure = e; }
        // A card that could not be made without the line shows nothing: no game was played.
        if (unmade is not null) throw new InvalidOperationException($"{card} could not be made without the line.", unmade);
        return (removed, failure);
    }

    private static async Task PartnerIsNotReadFromTheDefinition()
    {
        var card = PartnerLinesInAGameTests.Family.PlayedCards().Order(StringComparer.Ordinal)
            .First(name => NamedCardFactory.DeclaredDefinitionOf(name) is not null);
        var (removed, failure) = await PlayWithout(card, definition => Replace(definition,
            face => new FaceDef(face.Printed, new Seq<Layers.AbilityDef>(face.Abilities.Where(
                a => a is not Layers.AbilityDef.Keyword { Name: "Partner" })), face.Spell)));
        removed.Should().BeTrue();
        failure.Should().BeNull("if the marker ever does something, partner leaves the excused families");
    }

    // The family's lines, on playable cards built from a definition whose record cites them and whose every family gives
    // a game.
    private static IEnumerable<(WholeLineFamily Family, FoundLine Line)> Candidates(string name) =>
        from family in FamilyRegistry.LineFamilies.Where(f => f.Name == name)
        from card in family.PlayedCards().Order(StringComparer.Ordinal)
        where NamedCardFactory.DeclaredDefinitionOf(card) is not null && CardImplementation.RefusalOf(card) is null
        where WholeCards.LinesOf(card).All(l => l.Family is null || WholeCards.LineGames.ContainsKey(l.Family.Name))
        from line in family.LinesOf(card)
        where WholeCards.LinesOf(card).Any(cited => cited.Number == line.Line && cited.Family?.Name == name)
        select (family, line);

    // The definition with the face changed; itself where no face changes.
    private static CardDefinition Replace(CardDefinition definition, Func<FaceDef, FaceDef> change)
    {
        var faces = definition.Faces.Select(change).ToList();
        if (faces.SequenceEqual(definition.Faces)) return definition;
        return new CardDefinition(definition.Name, definition.Layout, new Seq<FaceDef>(faces), definition.DefinitionKey)
        {
            Meld = definition.Meld,
        };
    }

    private static CardDefinition Without(CardDefinition definition, WholeLineFamily family, FoundLine line)
    {
        var abilities = family.DefineOn(EmbeddedCardRepository.Shared.GetByName(line.Card)!, line.Reading);
        var spell = family.DefineSpell(line.Reading);
        return Replace(definition, face => RemoveAbilities(face,
            (ability, _) => abilities is { } frames && frames.Contains(ability),
            spell is not null && face.Spell is { } cast && cast.Effect.Equals(spell.Effect) ? Emptied(cast) : face.Spell));
    }

    private static FaceDef RemoveAbilities(FaceDef face, Func<Layers.AbilityDef, int, bool> remove, SpellDef? spell)
    {
        var remaining = face.Abilities.Where((ability, index) => !remove(ability, index)).ToList();
        var reads = remaining.OfType<FrameDef>().SelectMany(frame => frame.Reads).Concat(spell?.Effect.Links ?? [])
            .Select(link => link.ReadsSlot).ToHashSet();
        // CR 607.2d still checks the link. Leave its slot declared so the game
        // can detect that the question and its answer have disappeared.
        foreach (var frame in face.Abilities.Where(remove).OfType<FrameDef>())
            if (frame.Sets is { } slot && reads.Contains(slot))
                remaining.Add(new UnaskedChoice(slot));
        return new FaceDef(face.Printed, new Seq<Layers.AbilityDef>(remaining), spell);
    }

    private sealed record UnaskedChoice(ChoiceSlot Slot) : FrameDef
    {
        internal override ChoiceSlot? Sets => Slot;
        internal override void Materialize(FrameBuildContext context) { }
    }

    private static SpellDef Emptied(SpellDef spell) =>
        new(spell.Targets, new NothingHappens());

    private sealed record NothingHappens : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context) => default;
    }

    // Every definition of the card with one ability fewer, or with a spell that does nothing.
    private static IEnumerable<Func<CardDefinition, CardDefinition>> OneFewer(string card)
    {
        var faces = NamedCardFactory.DefinitionOf(card)!.Faces;
        for (var f = 0; f < faces.Count; f++)
        {
            var at = f;
            for (var i = 0; i < faces[f].Abilities.Count; i++)
            {
                var dropped = i;
                yield return definition => Replace(definition, face => !ReferenceEquals(face, definition.Faces[at]) ? face
                    : RemoveAbilities(face, (_, index) => index == dropped, face.Spell));
            }

            if (faces[f].Spell is not null)
                yield return definition => Replace(definition, face =>
                    !ReferenceEquals(face, definition.Faces[at]) || face.Spell is null ? face
                        : new FaceDef(face.Printed, face.Abilities, Emptied(face.Spell)));
        }
    }
}
