using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5940 — the family of the printed line that gives the creature a card is attached to a change of power and toughness
/// and keywords (CR 301.5, 303.4, 611.3a, 613.1f, 613.4c). Every card with a factory or a definition that prints the line is
/// played in real games, beside two 3/5s with no ability and an opponent's: nothing changes until the card is attached; then
/// the creature it is on has exactly the printed change and exactly the printed keywords, and no other creature does.
/// An Equipment goes to the second creature through its own equip ability and the first is back at 3/5 with no keyword
/// (CR 301.5c); an Aura enters attached to the first (CR 303.4f). When the card leaves, all of it ends at once
/// (CR 611.3b). The scenarios seat the same game three other ways: the controller does not own the card (CR 108.3, 110.2),
/// three players with the controller third and on another's turn (CR 102.3), and a token copy, which enters unattached
/// as an Equipment and attached to the chosen creature as an Aura (CR 707.2, 303.4f). The citation is
/// <c>family:static-bonus(equipped +1/+1 trample)</c>.
/// Group bonuses use the same games. A subtype bonus reaches matching creatures of the source's controller,
/// and checks the printed source inclusion (CR 109.5, 611.3a–b). Group keyword grants can depend on combat.
/// <para>What each keyword does is its own family's proof, and the cases of <see cref="StaticBonusProofTests"/> play the
/// ones a layer can change what a game does with (haste, hexproof, deathtouch, lifelink).</para>
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(StaticBonusFamily))]
[PlaysFamily("static-bonus")]
public sealed class StaticBonusLinesInAGameTests
{
    /// <summary>Cards whose line does not hold yet in these games, sorted by name, each value starting with its open
    /// item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Quietus Spike"] = "#4290 its factory gives the equipped creature no deathtouch (the line has no effect)",
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("static-bonus");

    public static TheoryData<string> Cards() => Family.Cards();

    /// <summary>The whole-card game (majik.project: whole-card games): a group bonus is played on a world of permanents that
    /// hold and lack each term, and each keyword it gives is then used on one that holds it.</summary>
    public static IPlaysLine LineGame => new CardLineGame(async (name, lines) =>
    {
        await Play(name, Variant.Plain);
        if (ControllerAuraCardsInAGameTests.Selects(EmbeddedCardRepository.Shared.GetByName(name)!)) return;
        // The line of an Aura or Equipment names one permanent, not a group: the game above checks its keywords.
        var groups = Family.LinesOf(name).Where(IsOfAGroup).ToList();
        foreach (var keyword in lines.Where(IsOfAGroup).SelectMany(l => StaticBonusFamily.Parse(l.Parameters)!.Keywords)
            .Concat(lines.SelectMany(l => StaticBonusGroupWorld.Continuation(l.Parameters)?.Keywords ?? []))
            .Select(k => k.ToLowerInvariant()).Distinct())
            await GrantedKeywordDoes.Check(name, groups, keyword);
        if (groups.Count > 0) SourceInItsGroup.Check(name, groups);
    }, containedFaults: true);

    private static bool IsOfAGroup(FoundLine line) =>
        StaticBonusFamily.Parse(line.Parameters) is { } parts && parts.Subject != StaticBonusFamily.TurnHexproof
        && !StaticBonusFamily.IsControlPair(line.Parameters)
        && !StaticControlInAGameTests.IsSoleCreature(parts.GroupCondition)
        && (parts.IsGroup || parts.Group is not null);

    /// <summary>A card with a factory or a definition has the ability; a card built from its text alone has none, so no
    /// family plays or claims its line. The Aura games cover ordinary hosts and the controller-restricted cohort.</summary>
    public static bool Plays(CardEntity card, PrintedLine line) =>
        EmbeddedCardRepository.HasFactory(card.Name)
        && (!card.TypeLine.Contains("Aura", StringComparison.Ordinal)
            || PrintedLines.Of(card).Any(printed => printed.Text == EnchantCreatureFamily.Keyword)
            || ControllerAuraCardsInAGameTests.Selects(card) || ReanimationAuraCardGames.Reanimates(card))
        && (!line.Text.StartsWith("Other ", StringComparison.Ordinal) && !IsWholeTeamBonus(line.Text) && !RequiresDefinition(card, line)
            || HasExactBonus(card, line));

    private static bool RequiresDefinition(CardEntity card, PrintedLine line) =>
        Family.Read(card, line) is { } reading && StaticBonusFamily.Parse(reading.Parameters) is
            { Group: not null } or { Subject: StaticBonusFamily.TurnHexproof } or { Protections.IsDefaultOrEmpty: false }
            || Family.Read(card, line) is { } attached && StaticBonusFamily.Parse(attached.Parameters) is { } parts
            && (parts.Restriction is not null || parts.Keywords.Any(k => k.Contains(' ') && k.Contains('{')
                || k.StartsWith("protection from ", StringComparison.Ordinal)));

    // A factory may install its own effect for these lines, so only a definition that holds the family's ability is played.
    private static bool IsWholeTeamBonus(string text) => text.StartsWith("Creatures you control get ", StringComparison.Ordinal);

    private static bool HasExactBonus(CardEntity card, PrintedLine line) =>
        NamedCardFactory.DefinitionOf(card.Name)?.Faces is [var face]
        && Family.Read(card, line) is { } reading
        && Family.Define(reading) is { Count: > 0 } defined
        && defined.All(face.Abilities.Contains);

    /// <summary>The creature the card goes on: a 3/5 with no ability.</summary>
    internal const string Host = "Siege Mastodon";

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryLine_GivesTheCreatureItIsOnExactlyItsChangeAndKeywords(string name) => Play(name, Variant.Plain);

    /// <summary>The per-card game, seated as <paramref name="variant"/> says.</summary>
    internal static async Task Play(string name, Variant variant)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        if (ReanimationAuraCardGames.Reanimates(card))
        {
            await ReanimationAuraCardGames.PlayStaticLine(name, seats: variant == Variant.ThreeSeats ? 3 : 2);
            return;
        }
        if (ControllerAuraCardsInAGameTests.Selects(card))
        {
            await ControllerAuraCardsInAGameTests.Play(name, variant == Variant.ThreeSeats ? 3 : 2, variant);
            return;
        }
        var lines = Family.LinesOf(name);
        lines.Should().NotBeEmpty();
        var ordinary = new List<FoundLine>();
        foreach (var line in lines)
        {
            var parts = StaticBonusFamily.Parse(line.Parameters)!;
            if (parts.Subject == StaticBonusFamily.TurnHexproof) PlayTurnHexproof(name, variant, parts);
            else if (StaticBonusFamily.IsControlPair(line.Parameters))
                StaticControlInAGameTests.PlayCommanderBonus(name, variant, line, parts);
            else if (StaticControlInAGameTests.IsSoleCreature(parts.GroupCondition))
                StaticControlInAGameTests.PlaySoleCreature(name, variant, parts);
            else ordinary.Add(line);
        }
        // A card with a line for any group is played with all its lines at once: their groups can overlap.
        var groups = ordinary.Where(IsOfAGroup).ToArray();
        if (groups.Any(line => StaticBonusFamily.Parse(line.Parameters)!.Group is not null))
            await PlayAnyGroup(name, variant, groups);
        else
            foreach (var line in groups) await PlayLine(name, variant, StaticBonusFamily.Parse(line.Parameters)!);
        foreach (var line in ordinary.Where(line => !IsOfAGroup(line)))
            await PlayLine(name, variant, StaticBonusFamily.Parse(line.Parameters)!);
    }

    private static void PlayTurnHexproof(string name, Variant variant, StaticBonusFamily.Parts parts)
    {
        using var game = Table.New(variant, deck: ScenarioKit.Library);
        var table = Table.Of(game);
        var world = parts.Group is { } group
            ? new StaticBonusGroupWorld(game, table.You, table.Foe, [new(group, null, parts.Keywords)])
            : null;
        game.SetTurn(table.Foe);
        var source = table.Arrive(name);
        source.HasEffectiveKeyword("Hexproof").Should().BeFalse();
        world?.Expect(false, "the source controller is not active");

        game.SetTurn(table.You);
        world?.Expect(true, "the source controller is active");
        world?.Later("a later permanent receives the grant too");
        var holder = parts.IncludesSource ? source : world?.Holder("hexproof");
        holder.Should().NotBeNull().And.BeAssignableTo<Permanent>();
        using (game.Game.EnterScope())
        {
            Rules.Targetability.CanTarget(holder!, table.You, null).Should().BeTrue();
            foreach (var opponent in game.Players.Where(p => p != table.You))
                Rules.Targetability.CanTarget(holder!, opponent, null).Should().BeFalse();
        }
        ScenarioKit.Leave(game, source);
        world?.Expect(false, "the grant ends when the source leaves");
    }

    private static async Task PlayLine(string name, Variant variant, StaticBonusFamily.Parts parts)
    {

        using var game = Table.New(variant, deck: parts.IsGroup || parts.Equipment ? null : ScenarioKit.Library);
        var table = Table.Of(game);
        var bystanders = parts.GroupSubtype is null && parts is not { IsGroup: true, Change: not null } ? []
            : table.Bystanders.Select(seat => (Permanent)game.Place(seat, Host)).ToArray();
        var before = Snapshot.Of(game);
        var first = (Permanent)game.Place(table.You, Host);
        var second = (Permanent)game.Place(table.You, Host);
        var theirs = (Permanent)game.Place(table.Foe, Host);

        if (parts.GroupSubtype is { } subtype) PlayGroupPt(game, table, name, parts, subtype, first, second, theirs, bystanders);
        else if (parts is { IsGroup: true, Change: not null }) PlayControlledPt(game, table, name, parts, first, second, theirs, bystanders);
        else if (parts.IsGroup) PlayGroup(game, table, name, parts, first, second, theirs);
        else if (parts.Equipment) await PlayEquipment(game, table, name, parts, first, second, theirs);
        else await PlayAura(game, table, name, parts, first, second, theirs);

        // At three seats a two-player line touches no third seat.
        foreach (var seat in table.Bystanders)
            ScenarioKit.Unchanged(before, Snapshot.Of(game), game.Players.ToList().IndexOf(seat));
    }

    // Any group the shared reader reads: a permanent for each way of holding or lacking its terms (CR 109.5, 611.3a).
    private static async Task PlayAnyGroup(string name, Variant variant, IReadOnlyList<FoundLine> lines)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var before = Snapshot.Of(game);
        var world = new StaticBonusGroupWorld(game, table.You, table.Foe, [.. lines.SelectMany(line =>
        {
            var parts = StaticBonusFamily.Parse(line.Parameters)!;
            var group = parts.Group ?? (ZoneSelector)((AbilityDef.Static)Family.Define(line.Reading)!.Value[0]).Effect.Affects;
            return StaticBonusGroupWorld.Lines(parts, line.Parameters, group);
        })]);
        world.Expect(false, "the source has yet to enter");

        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var source = StaticBonusGroupWorld.Choices(lines.Select(line => Group(line))).Count > 0
            ? EnterChoosing(game, table, name, variant)
            : CreatureAuraEnchantGame.HasOrdinaryDefinition(card)
                ? CreatureAuraEnchantGame.PlaceSource(game, table, name)
                : table.Arrive(name);
        source.Controller.Should().BeSameAs(table.You);
        world.Source = source;
        foreach (var guard in world.Conditions)
            await StaticGroupConditionGame.Verify(game, source, guard, reason => world.Expect(true, reason));
        world.Expect(true, $"{name} gives each group exactly what its lines say");
        world.Later("a permanent that comes later has it too");
        world.ExpectSource(source);

        ScenarioKit.Leave(game, source);
        world.Expect(false, "the bonus ends when the source leaves");

        // At three seats a line that names "you" touches no third seat.
        if (!lines.Any(line => line.Parameters.Contains("you_control", StringComparison.Ordinal)))
            return;
        foreach (var seat in table.Bystanders)
            ScenarioKit.Unchanged(before, Snapshot.Of(game), game.Players.ToList().IndexOf(seat));
    }

    private static ObjectFilter Group(FoundLine line)
    {
        var parts = StaticBonusFamily.Parse(line.Parameters)!;
        return (parts.Group ?? (ZoneSelector)((AbilityDef.Static)((IEnumerable<AbilityDef>)Family.Define(
            new LineReading(Family.Name, line.Parameters))!).Single()).Effect.Affects).Filter;
    }

    // CR 614.12 — the source chooses as it enters, on a real move. Its owner chooses; a copy of it chooses anew.
    private static Permanent EnterChoosing(TestGame game, Table table, string name, Variant variant)
    {
        StaticBonusGroupWorld.Choose(game, table.Owner);
        var entered = (Permanent)game.Enter(table.Owner, name);
        if (variant != Variant.Copy && ReferenceEquals(table.Owner, table.You)) return entered;
        if (variant == Variant.Copy) StaticBonusGroupWorld.Choose(game, table.You);
        return table.TakeNow(entered);
    }

    private static void PlayGroupPt(TestGame game, Table table, string name, StaticBonusFamily.Parts parts,
        CardSubtype subtype, Permanent first, Permanent second, Permanent theirs, Permanent[] bystanders)
    {
        game.Services.Effects.Register(TypeEffects.AddSubtype(first, subtype));
        game.Services.Effects.Register(TypeEffects.AddSubtype(theirs, subtype));
        foreach (var bystander in bystanders) game.Services.Effects.Register(TypeEffects.AddSubtype(bystander, subtype));
        Expect(first, parts, false, "the source has yet to enter");

        var source = table.Arrive(name);
        source.Controller.Should().BeSameAs(table.You);
        Expect(first, parts, true, $"{name} gives its controller's {subtype} exactly the printed change");
        Expect(second, parts, false, "the controller's other creature lacks the subtype");
        Expect(theirs, parts, false, "an opponent controls this creature with the subtype");
        foreach (var bystander in bystanders) Expect(bystander, parts, false, "the other seats get no bonus either");
        if (source is Creature creature && CurrentCharacteristics.HasSubtype(source, subtype) && parts.Change is { } bonus)
        {
            var (power, toughness) = parts.ExcludesSource ? (0, 0) : bonus;
            StaticBonusProof.Stats(source).Should().Be((creature.BasePower + power, creature.BaseToughness + toughness));
        }

        ScenarioKit.Leave(game, source);
        Expect(first, parts, false, "the bonus ends when the source leaves");
    }

    // Every creature of the source's controller, and no other player's (CR 109.5, 611.3a, 613.4c).
    private static void PlayControlledPt(TestGame game, Table table, string name, StaticBonusFamily.Parts parts,
        Permanent first, Permanent second, Permanent theirs, Permanent[] others)
    {
        Expect(first, parts, false, "the source has yet to enter");
        var source = table.Arrive(name);
        source.Controller.Should().BeSameAs(table.You);
        var noncreature = (Permanent)game.Place(table.You, "Forest");

        Expect(first, parts, true, $"{name} gives each creature of its controller {Printed(parts)}");
        Expect(second, parts, true, "every creature of that player");
        Expect(theirs, parts, false, "an opponent controls this creature");
        foreach (var other in others) Expect(other, parts, false, "nor does the third seat get it");
        noncreature.IsEffectivelyCreature().Should().BeFalse();
        var later = (Permanent)game.Place(table.You, Host);
        Expect(later, parts, true, "a creature that comes later has it too (CR 611.3a)");

        ScenarioKit.Leave(game, source);
        Expect(first, parts, false, "the bonus ends when the source leaves");
        Expect(later, parts, false, "the bonus ends when the source leaves");
    }

    private static void PlayGroup(TestGame game, Table table, string name, StaticBonusFamily.Parts parts,
        Permanent first, Permanent second, Permanent theirs)
    {
        var source = table.Arrive(name);
        source.Controller.Should().BeSameAs(table.You);
        var noncreature = (Permanent)game.Place(table.You, "Forest");
        var keyword = parts.Keywords[0];

        LiveAttack.Announce(LiveAttack.Declare(table.Foe, table.You, theirs));
        Expect(theirs, parts, false, "an opponent's attacker gets no grant");
        Expect(first, parts, !parts.AttackingOnly, "the controller's creature is outside this combat");
        LiveAttack.End(table.Foe);

        LiveAttack.Announce(LiveAttack.Declare(table.You, table.Foe, first));
        Expect(first, parts, true, $"{name} grants {keyword} to the controller's attacking creature");
        Expect(second, parts, !parts.AttackingOnly, "only the printed group receives the keyword");
        noncreature.HasEffectiveKeyword(keyword).Should().BeFalse();
        LiveAttack.End(table.You);
        Expect(first, parts, !parts.AttackingOnly, "the creature is no longer attacking");

        LiveAttack.Announce(LiveAttack.Declare(table.You, table.Foe, first));
        ScenarioKit.Leave(game, source);
        Expect(first, parts, false, "the grant ends when the source leaves");
        Expect(second, parts, false, "the whole grant ends together");
    }

    private static async Task PlayEquipment(
        TestGame game, Table table, string name, StaticBonusFamily.Parts parts, Permanent first, Permanent second, Permanent theirs)
    {
        var (power, toughness) = parts.Change ?? (0, 0);
        var card = table.Variant == Variant.Copy
            ? await EquippedCreatureGetsLinesInAGameTests.CopyOfAnEquippedOriginal(game, table, name, power, toughness)
            : table.Arrive(name);
        // What the Equipment's entry triggered is its other lines' proof.
        await game.ResolveAsync();
        card.Controller.Should().Be(table.You);
        Expect(first, parts, false, "nothing is equipped yet (CR 301.5)");
        Expect(second, parts, false, "nothing is equipped yet (CR 301.5)");

        await EquippedCreatureGetsLinesInAGameTests.Attach(game, table, card, first);
        Expect(first, parts, true, $"{name} gives the creature it equips {Printed(parts)} (CR 613.1f, 613.4c)");
        Expect(second, parts, false, "only the equipped creature (CR 301.5c)");
        Expect(theirs, parts, false, "only the equipped creature");

        await EquippedCreatureGetsLinesInAGameTests.Attach(game, table, card, second);
        Expect(first, parts, false, "the change follows the host: the old one is as it was (CR 301.5c, 611.3a)");
        Expect(second, parts, true, "and the new host has it");

        ScenarioKit.Leave(game, card);
        Expect(second, parts, false, "the static ability ends with the Equipment (CR 611.3b)");
        Expect(first, parts, false, "and nothing is left of it");
    }

    private static async Task PlayAura(
        TestGame game, Table table, string name, StaticBonusFamily.Parts parts, Permanent first, Permanent second, Permanent theirs)
    {
        var aura = (Permanent)game.Place(table.Owner, name, ZoneType.Hand);
        Expect(first, parts, false, "nothing is enchanted yet (CR 303.4)");
        foreach (var seat in game.Players)
            game.Script(seat).OtherTargets = request => [.. request.LegalCandidates.Take(request.MinTargets)];
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, table.Owner, auraEntry: AuraEntry.AttachedTo(first));
        if (table.Variant == Variant.Copy)
        {
            // The token copy is the Aura that is on the battlefield; the card it copies goes (CR 707.2, 400.7).
            var token = TokenFactory.CreateCopies(aura, table.You, 1, game.Services.Zones, auraEntry: AuraEntry.AttachedTo(first)).Single();
            ScenarioKit.Leave(game, aura);
            aura = token;
        }
        else if (table.Variant == Variant.ControlChange) aura.ChangeController(table.You);
        await game.ResolveAsync();
        game.Services.Effects.ExpireEndOfTurn();
        game.CheckStateBasedActions();

        aura.Controller.Should().Be(table.You);
        aura.AttachedTo.Should().BeSameAs(first, $"{name} entered attached to the creature (CR 303.4f)");
        var wearers = new[] { first, second, theirs };
        foreach (var reading in Family.LinesOf(name))
            if (StaticBonusFamily.Parse(reading.Parameters)?.AttachmentCondition is { } condition)
                await StaticPlayerConditionGame.PrepareFalse(game, table.You, condition);
        var enchanted = wearers.Select(creature => (Stats: StaticBonusProof.Stats(creature),
            Skills: StaticBonusProof.Keywords(creature).ToArray())).ToArray();
        if (parts.AttachmentCondition is { } filter)
        {
            var undo = await StaticPlayerConditionGame.Enable(game, table.You, aura, filter);
            var (powerOn, toughnessOn) = StaticBonusProof.Stats(first);
            var baseline = enchanted[0];
            (powerOn - baseline.Stats.Item1, toughnessOn - baseline.Stats.Item2).Should().Be(parts.Change ?? (0, 0));
            StaticBonusProof.Keywords(first).Except(baseline.Skills).Should().Equal(StaticBonusProof.Shown(parts));
            await undo();
            StaticBonusProof.Stats(first).Should().Be(baseline.Stats);
            StaticBonusProof.Keywords(first).Should().Equal(baseline.Skills);
            ScenarioKit.Leave(game, aura);
            return;
        }
        StaticBonusProof.ExpectProtection(first, parts, true, "the Aura protects its host");
        StaticBonusProof.ExpectWard(first, parts, true, "the Aura gives its host the ward");
        StaticBonusProof.ExpectRestriction(game, first, parts, true, "the Aura restricts its host");
        StaticBonusProof.ExpectRestriction(game, second, parts, false, "only the host");

        // CR 611.3b, 613.4c, 514.2: compare the same creatures after the temporary effects have expired.
        // A counter placed by an entry trigger is still present on both sides of the comparison.
        ScenarioKit.Leave(game, aura);
        var (power, toughness) = parts.Change ?? (0, 0);
        for (var index = 0; index < wearers.Length; index++)
        {
            var wearer = wearers[index];
            var (withPower, withToughness) = enchanted[index].Stats;
            var (withoutPower, withoutToughness) = StaticBonusProof.Stats(wearer);
            (withPower - withoutPower, withToughness - withoutToughness).Should()
                .Be(index == 0 ? (power, toughness) : (0, 0), "only the current host receives the static bonus");
            enchanted[index].Skills.Except(StaticBonusProof.Keywords(wearer)).Should()
                .Equal(index == 0 ? StaticBonusProof.Shown(parts) : [], "only the current host receives the static keywords");
            StaticBonusProof.ExpectProtection(wearer, parts, false, "the static protection ends with the Aura");
            StaticBonusProof.ExpectWard(wearer, parts, false, "the ward ends with the Aura");
            StaticBonusProof.ExpectRestriction(game, wearer, parts, false, "the restriction ends with the Aura");
        }
    }

    /// <summary>The creature has exactly the printed change and keywords, or none of them.</summary>
    internal static void Expect(Permanent creature, StaticBonusFamily.Parts parts, bool has, string because)
    {
        var (power, toughness) = has ? parts.Change ?? (0, 0) : (0, 0);
        StaticBonusProof.Stats(creature).Should().Be((3 + power, 5 + toughness), because);
        StaticBonusProof.Keywords(creature).Should().Equal(has ? StaticBonusProof.Shown(parts) : [], because);
        StaticBonusProof.ExpectProtection(creature, parts, has, because);
        StaticBonusProof.ExpectWard(creature, parts, has, because);
    }

    private static string Printed(StaticBonusFamily.Parts parts) =>
        string.Join(' ', new[] { parts.Change is { } c ? $"{c.Power:+0;-0;+0}/{c.Toughness:+0;-0;+0}" : null,
            parts.Keywords.IsEmpty ? null : string.Join(", ", parts.Keywords) }.OfType<string>());
}
