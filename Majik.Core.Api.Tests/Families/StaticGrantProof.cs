using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="StaticGrantFamily"/>: the reading as the family's definition on a creature of another name, with a
/// creature of the group on each side. The permanent you control has exactly the printed change, keywords and one quoted
/// trigger, which does what is printed for its controller; the other player's has none; and all of it ends with the source
/// (CR 611.3a, 613.1f). The quotes played are those of the pool lines that are read and fixtures with a change and a keyword.
/// </summary>
public sealed class StaticGrantProof : WholeLineProof<StaticGrantFamily>
{
    private const string Observed = "observed";
    private const string Original = "original";

    private const string Draws = "Whenever this creature deals combat damage to a player, draw a card.";
    private const string Counters = "Whenever this creature deals combat damage to a player, put a +1/+1 counter on it.";

    // The pool prints no line with a change or a keyword before the quote yet.
    private static readonly LineReading Fixture = new(StaticGrantFamily.FamilyName,
        $"Creatures you control;+1/+1;flying;{Draws}");

    private sealed record Seen((int, int, string) Mine, int Triggers, (int, int, string) Theirs, int TheirTriggers, int Drawn,
        int Countered, int Exiled, int TriggersAfter, int FoughtDamage, bool Died, int Discarded, int Ventures, (int Power, int Toughness, int Firings) Block);

    public override IEnumerable<LineReading> PoolReadings => [.. PrintedReadings, Fixture];

    public override string PartitionOf(LineReading node) => StaticGrantFamily.PartitionOf(node) ?? "";

    public override Scene NewScene() => new([["Isamaru, Hound of Konda"], ["Isamaru, Hound of Konda"]]);

    // A quote that names its granter is read on a card of that name (CR 201.5a).
    protected override CardEntity Host(LineReading node) => StaticGrantFamily.Parse(node.Parameters)!.Subject switch
    {
        var subject when subject.StartsWith("Enchanted ", StringComparison.Ordinal) => new() { Name = "Fixture Charm", TypeLine = "Enchantment — Aura" },
        "Equipped creature" => new() { Name = "Fixture Blade", TypeLine = "Artifact — Equipment" },
        _ => new() { Name = GranterNamed(node) ?? "Fixture Overseer", TypeLine = "Creature — Bird" },
    };

    private static string? GranterNamed(LineReading node)
    {
        var quote = StaticGrantFamily.Parse(node.Parameters)!.Quote;
        const string fight = "fight ";
        var at = quote.IndexOf(fight, StringComparison.Ordinal);
        return at < 0 ? null : quote[(at + fight.Length)..^1];
    }

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts[Original] = node;
        for (var i = 0; i < 4; i++) scene.Game.Place(scene.You, "Forest", ZoneType.Library);
        DungeonGameBoard.Arrange(scene.Game);
    }

    private static Permanent CreatureRecipient(TestGame game, Player player, string subject)
    {
        // Layer 7 changes size only on a creature (CR 208.3). The whole-card games also use noncreature bearers.
        var body = CardDefinition.Creature("Size Fixture", "{2}", 2, 2);
        var definition = subject switch
        {
            "All Slivers" => body.WithSubtype(CardSubtype.Sliver),
            "All Spirits" => body.WithSubtype(CardSubtype.Spirit),
            "All artifacts" or "Enchanted artifact" => body.WithType(CardType.Artifact),
            "Other enchantments" => body.WithType(CardType.Enchantment),
            "Enchanted land" => body.WithType(CardType.Land),
            "Enchanted permanent" => body,
            _ => null,
        };
        return definition is null ? QuotedLiveGrantGames.Recipient(game, player, subject)
            : (Permanent)game.Place(player, (Card)DefinitionBuild.Build(definition.Build(), player));
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var initial = StaticGrantFamily.Parse(((LineReading)scene.Facts[Original]!).Parameters)!;
        if (QuotedLiveGrantGames.Plays(initial))
        {
            var liveDefinition = StaticGrantFamily.IsAttached(initial.Subject)
                ? CardDefinition.Artifact(Host(node).Name, "{2}").WithSubtype(CardSubtype.Equipment)
                : CardDefinition.Enchantment(Host(node).Name, "{2}");
            foreach (var ability in omitLine ? [] : Family.DefineOn(Host(node), node) ?? [])
                liveDefinition.WithAbility(ability);
            var granter = (Permanent)scene.Game.Place(scene.You, (Card)DefinitionBuild.Build(liveDefinition.Build(), scene.You));
            var liveMine = CreatureRecipient(scene.Game, scene.You, initial.Subject);
            var liveTheirs = QuotedLiveGrantGames.Recipient(scene.Game, scene.Game.Bob, initial.Subject);
            if (StaticGrantFamily.IsAttached(initial.Subject)) granter.AttachTo(liveMine);
            if (initial.Subject == "Commander creatures you own")
            {
                liveMine.ChangeController(scene.Game.Bob);
                liveTheirs.ChangeController(scene.You);
            }
            var (power, toughness, keywords) = Read(liveMine);
            var own = QuotedLiveGrantGames.Abilities(liveMine);
            var other = QuotedLiveGrantGames.Abilities(liveTheirs);
            scene.Game.Leave(granter, ZoneType.Graveyard);
            var (beforePower, beforeToughness, beforeKeywords) = Read(liveMine);
            scene.Facts[Observed] = (own, other, QuotedLiveGrantGames.Abilities(liveMine),
                power - beforePower, toughness - beforeToughness, keywords, beforeKeywords);
            return;
        }
        if (StaticGrantFamily.PartitionOf((LineReading)scene.Facts[Original]!) == StaticGrantFamily.InstructionActivation)
        {
            var original = (LineReading)scene.Facts[Original]!;
            var abilities = omitLine ? [] : Family.DefineOn(Host(node), node) ?? [];
            await GrantedInstructionGames.PlayFixture(scene, Host(original), StaticGrantFamily.Parse(original.Parameters)!, abilities);
            return;
        }
        if (StaticGrantFamily.IsAttached(StaticGrantFamily.Parse(node.Parameters)!.Subject))
        {
            await PlayAttached(node, scene, omitLine);
            return;
        }
        var game = scene.Game;
        var you = scene.You;
        var parts = StaticGrantFamily.Parse(node.Parameters)!;
        var definition = CardDefinition.Creature(Host(node).Name, "{4}", 3, 5);
        if (!omitLine)
        {
            var abilities = Family.DefineOn(Host(node), node)
                ?? throw new NotSupportedException($"{node} has no definition form.");
            foreach (var ability in abilities) definition.WithAbility(ability);
        }
        var mine = StaticGrantLinesInAGameTests.GroupBearer(game, you, parts.Subject);
        var theirs = StaticGrantLinesInAGameTests.GroupBearer(game, game.Bob, parts.Subject);
        var card = (Permanent)game.Place(you, (Permanent)DefinitionBuild.Build(definition.Build(), you));
        using var scope = game.Game.EnterScope();
        game.CheckStateBasedActions();

        var seen = Read(mine);
        var theirsSeen = Read(theirs);
        var triggers = mine.Abilities.OfType<ITriggeredAbility>().Count();
        var theirTriggers = theirs.Abilities.OfType<ITriggeredAbility>().Count();
        var (library, counters) = (you.Zones.Library.Count, mine.Counters.Count(CounterType.PlusOnePlusOne));
        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();
        var ventures = game.Record<VentureMarkerMovedEvent>();
        // An attached reading's subject mutant brings its "you may" quote here.
        if (parts.Quote.Contains("you may ", StringComparison.Ordinal))
            game.Script(you).QueueYesNo(true);
        var block = default((int Power, int Toughness, int Firings));
        if (StaticGrantLinesInAGameTests.IsBlockedQuote(parts.Quote))
            block = await StaticGrantLinesInAGameTests.ResolveBlockedQuote(game, you, game.Bob, mine);
        else if (StaticGrantLinesInAGameTests.IsSelfTap(parts.Quote)) Fx.Tap(mine, game.Bob).Should().BeTrue();
        else DamageFunnel.Deal(game.Bob, 1, mine, combat: true, events: game.Services.EventBus);
        await game.ResolveAsync();
        var (drawn, countered) = (draws.Count(e => e.Player == you), mine.Counters.Count(CounterType.PlusOnePlusOne) - counters);
        var exiled = library - you.Zones.Library.Count - drawn;
        var (fought, died) = (0, false);
        if (GranterNamed(node) is not null)
        {
            game.Script(you).QueueYesNo(true);
            game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)mine, game.Bob));
            await game.ResolveAsync();
            (fought, died) = (card.MarkedDamage, mine.Zone == ZoneType.Graveyard);
        }
        // A mutant's bigger creature can kill the granter in the fight.
        if (card.Zone == ZoneType.Battlefield) game.Leave(card, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        scene.Facts[Observed] = new Seen(seen, triggers, theirsSeen, theirTriggers, drawn, countered, exiled,
            theirs.Abilities.OfType<ITriggeredAbility>().Count() + (died ? 0 : mine.Abilities.OfType<ITriggeredAbility>().Count()),
            fought, died, discards.Count(e => e.Player == you), ventures.Count(e => e.Player == you), block);
    }

    private static (int, int, string) Read(Permanent card)
    {
        var (power, toughness) = StaticBonusProof.Stats(card);
        return (power, toughness, string.Join(",", StaticBonusProof.Keywords(card)));
    }

    private sealed record Worn((int, int, string) Host, int Triggers, (int, int, string) Beside, (int, int, string) Theirs,
        int Others, StaticGrantLinesInAGameTests.Outcome Outcome, int TriggersAfter);

    // The reading on an Equipment or Aura with no other text but "Enchant creature", attached to one of your two creatures.
    private async Task PlayAttached(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var host = Host(node);
        var equipment = host.TypeLine.Contains("Equipment", StringComparison.Ordinal);
        var definition = equipment
            ? CardDefinition.Artifact(host.Name, "{1}").WithSubtypes(CardSubtype.Equipment)
            : CardDefinition.Enchantment(host.Name, "{1}").WithSubtypes(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef());
        if (!omitLine)
        {
            var abilities = Family.DefineOn(host, node) ?? throw new NotSupportedException($"{node} has no definition form.");
            foreach (var ability in abilities) definition.WithAbility(ability);
        }
        var first = (Permanent)game.Place(you, "Metallic Sliver");
        var second = (Permanent)game.Place(you, "Metallic Sliver");
        var theirs = (Permanent)game.Place(game.Bob, "Metallic Sliver");
        var card = game.Place(you, (Permanent)DefinitionBuild.Build(definition.Build(), you));
        using var scope = game.Game.EnterScope();
        card.AttachTo(first);
        game.CheckStateBasedActions();
        var seen = (Read(first), StaticGrantLinesInAGameTests.Granted(first), Read(second), Read(theirs),
            StaticGrantLinesInAGameTests.Granted(second) + StaticGrantLinesInAGameTests.Granted(theirs));
        var outcome = await StaticGrantLinesInAGameTests.Fire(game, Table.Of(game), first,
            StaticGrantFamily.Parse(node.Parameters)!.Quote);
        if (card.Zone == ZoneType.Battlefield) game.Leave(card, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        scene.Facts[Observed] = new Worn(seen.Item1, seen.Item2, seen.Item3, seen.Item4, seen.Item5, outcome,
            first.Zone == ZoneType.Battlefield ? StaticGrantLinesInAGameTests.Granted(first) : 0);
    }

    private static void CheckAttached(StaticGrantFamily.Parts parts, Worn seen)
    {
        var (power, toughness) = parts.Change ?? (0, 0);
        var keywords = string.Join(",", parts.Keywords.Select(k => k.ToLowerInvariant()).Order(StringComparer.Ordinal));
        seen.Host.Should().Be((1 + power, 1 + toughness, keywords), "the attached creature has the printed change (CR 613.4c)");
        seen.Triggers.Should().Be(1, "it has the quoted trigger once (CR 613.1f)");
        seen.Beside.Should().Be((1, 1, ""), "only the attached creature is affected");
        seen.Theirs.Should().Be((1, 1, ""), "only the attached creature is affected");
        seen.Others.Should().Be(0, "no other creature has the trigger");
        seen.Outcome.Should().Be(StaticGrantLinesInAGameTests.Expected(parts, nonlands: 3), "the quoted trigger does what is printed, once");
        seen.TriggersAfter.Should().Be(0, "the grant ends with its source (CR 611.3a)");
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var parts = StaticGrantFamily.Parse(node.Parameters)!;
        if (QuotedLiveGrantGames.Plays(parts))
        {
            var (own, other, gone, livePower, liveToughness, liveKeywords, beforeKeywords) =
                ((string[], string[], string[], int, int, string, string))scene.Facts[Observed]!;
            var expected = QuotedLiveGrantGames.Quotes(parts);
            Assert.Equal(expected, own);
            var restricted = StaticGrantFamily.IsAttached(parts.Subject)
                || parts.Subject == "Commander creatures you own" || parts.Subject.EndsWith("you control", StringComparison.Ordinal);
            Assert.Equal(restricted ? [] : expected, other);
            Assert.Empty(gone);
            Assert.Equal(parts.Change ?? (0, 0), (livePower, liveToughness));
            var expectedKeywords = beforeKeywords.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Union(parts.Keywords).Order(StringComparer.Ordinal);
            Assert.Equal(expectedKeywords, liveKeywords.Split(',', StringSplitOptions.RemoveEmptyEntries));
            return;
        }
        if (StaticGrantFamily.PartitionOf(node) == StaticGrantFamily.InstructionActivation) return;
        if (StaticGrantFamily.IsAttached(parts.Subject))
        {
            CheckAttached(parts, scene.Facts[Observed].Should().BeOfType<Worn>().Subject);
            return;
        }
        var seen = scene.Facts[Observed].Should().BeOfType<Seen>().Subject;
        var (power, toughness) = parts.Change ?? (0, 0);
        var keywords = string.Join(",", parts.Keywords.Select(k => k.ToLowerInvariant()).Order(StringComparer.Ordinal));
        seen.Mine.Should().Be((1 + power, 1 + toughness, keywords), "your permanent of the group has the printed change (CR 613.4c)");
        seen.Theirs.Should().Be((1, 1, ""), "another player's permanent is not in the group (CR 109.5)");
        seen.Triggers.Should().Be(1, "it has the quoted trigger once (CR 613.1f)");
        var yoursOnly = parts.Subject.EndsWith("you control", StringComparison.Ordinal);
        seen.TheirTriggers.Should().Be(yoursOnly ? 0 : 1);
        seen.TriggersAfter.Should().Be(0, "the grant ends with its source (CR 611.3a)");
        var quote = parts.Quote;
        seen.Block.Should().Be(StaticGrantLinesInAGameTests.IsBlockedQuote(quote) ? (2, 2, 2) : (0, 0, 0));
        (seen.Drawn, seen.Countered, seen.Exiled, seen.Discarded).Should().Be(
            (quote.Contains("draw a card", StringComparison.Ordinal) ? 1 : quote.Contains("draw two", StringComparison.Ordinal) ? 2 : 0,
                quote.Contains("+1/+1 counter", StringComparison.Ordinal) ? 1 : 0,
                quote.Contains("exile the top card", StringComparison.Ordinal) ? 1 : 0,
                quote.Contains("discard a card", StringComparison.Ordinal) ? 1 : 0),
            "the quoted trigger does what is printed, once");
        seen.Ventures.Should().Be(quote.Contains("venture into the dungeon", StringComparison.Ordinal) ? 1 : 0);
        // The group's 1/1 and the 3/5 granter deal each other damage (CR 701.14a).
        (seen.FoughtDamage, seen.Died).Should().Be(StaticGrantLinesInAGameTests.IsAttackFight(quote) ? (1, true) : (0, false));
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var terms = node.Parameters.Split(';', 4);
        LineReading With(int at, string value) =>
            node with { Parameters = string.Join(';', terms.Select((t, i) => i == at ? value : t)) };
        var attached = StaticGrantFamily.IsAttached(terms[0]);
        var activated = !StaticGrantFamily.IsTriggerQuote(terms[3]);
        if (StaticGrantFamily.Parse(node.Parameters) is { } parts && QuotedLiveGrantGames.Plays(parts))
        {
            yield return With(0, terms[0] == "Commander creatures you own" ? "Creatures you control" : "Commander creatures you own");
            if (terms[0] == "Commander creatures you own")
                yield return With(0, "Commander creatures you control");
            yield return With(1, terms[1] == "+7/+7" ? "+6/+6" : "+7/+7");
            yield return With(2, terms[2].Contains("reach", StringComparison.Ordinal) ? "menace" : "reach");
            yield return With(3, parts.SecondQuote is not null ? parts.Quote : terms[3] + " Extra wording.");
            yield break;
        }
        if (StaticGrantFamily.PartitionOf(node) == StaticGrantFamily.InstructionActivation)
        {
            if (terms[0] != "Enchanted land" && terms[0] != "Enchanted artifact" && terms[0] != "Enchanted permanent")
                yield return With(1, terms[1] == "+7/+7" ? "+6/+6" : "+7/+7");
            yield return With(2, terms[2].Contains("reach", StringComparison.Ordinal) ? "menace" : "reach");
            yield return With(3, terms[3] + " Activate only after a double rainbow.");
            yield break;
        }
        // An attached copy remains an attached grant.
        if (!activated) yield return With(0, attached ? "Creatures you control" : "Goblin creatures you control");
        yield return With(1, terms[1] == "+7/+7" ? "+6/+6" : "+7/+7");
        yield return With(2, terms[2].Contains("reach", StringComparison.Ordinal) ? "menace" : "reach");
        if (!attached)
        {
            yield return With(3, terms[3] == Counters ? Draws : Counters);
            if (StaticGrantLinesInAGameTests.IsBlockedQuote(terms[3]))
                yield return With(3, terms[3].Replace("+1/+1", "+2/+1", StringComparison.Ordinal));
        }
        else if (activated)
        {
            // CR 602.2b, 603.7, 701.13a. Vary the cost, action and timing independently.
            yield return With(3, terms[3].Replace("{T}", "{0}", StringComparison.Ordinal));
            yield return With(3, terms[3].Replace("Exile that token", "Sacrifice that token", StringComparison.Ordinal));
            yield return With(3, terms[3].Replace("the next end step", "your next end step", StringComparison.Ordinal));
        }
        else
        {
            yield return With(3, terms[3][..(terms[3].IndexOf(", ", StringComparison.Ordinal) + 2)]
                + (terms[3].Contains("draw a card", StringComparison.Ordinal) ? "put a +1/+1 counter on it." : "draw a card."));
            const string hit = "deals combat damage to a creature";
            if (terms[3].Contains(hit, StringComparison.Ordinal))
                yield return With(3, terms[3].Replace(hit, "blocks a creature", StringComparison.Ordinal));
        }
    }
}
