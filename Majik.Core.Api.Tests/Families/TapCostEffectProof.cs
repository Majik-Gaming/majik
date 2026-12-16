using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// An activation paid by tapping other permanents changes one object's power and toughness, or gives it a keyword, until
/// cleanup (CR 602.2b, 701.26a, 514.2). The game places one permanent more than the cost needs, so the engine has to ask,
/// and reads what it offered, what it tapped and what changed.
/// </summary>
public sealed partial class TapCostEffectProof : WholeLineProof<TapCostEffectFamily>
{
    private const string Original = "original";

    [GeneratedRegex(@"^Tap (?<amount>an|another|two|three|four|five)(?<other> other)? untapped (?<noun>.+) you control$")]
    private static partial Regex TapPart();

    /// <summary>What a printed cost asks for, spelled out here rather than read from the engine's cost.</summary>
    internal sealed record Ask(int Count, bool Another, string Noun, bool TapsSource, string Mana)
    {
        internal static Ask Of(string costs)
        {
            var parts = costs.Split(", ");
            var tap = parts.Select(part => TapPart().Match(part)).Single(match => match.Success);
            var amount = tap.Groups["amount"].Value;
            var count = amount switch { "an" or "another" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5,
                _ => throw new ArgumentException($"'{amount}' is no count.", nameof(costs)) };
            return new Ask(count, amount == "another" || tap.Groups["other"].Success, tap.Groups["noun"].Value,
                parts.Contains("{T}"), string.Concat(parts.Where(part => part.StartsWith('{') && part != "{T}")));
        }
    }

    private static string[] Parts(LineReading reading) => reading.Parameters.Split(';');

    public override string PartitionOf(LineReading node) => Parts(node)[0];

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self is null || node.Self.StartsWith("This ", StringComparison.Ordinal)
            || node.Self.StartsWith("this ", StringComparison.Ordinal) ? "Tap cost fixture" : node.Self,
        TypeLine = "Artifact Creature — Golem",
        OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Original] = node;

    // The source is of the noun's kind where a creature can be, so that "an" and "another" tap differently.
    private static CardDefinitionBuilder SourceOf(string name, string noun)
    {
        var source = CardDefinition.Creature(name, "{1}", 2, 2).WithType(CardType.Artifact);
        return noun switch
        {
            "Beast" or "Beasts" => source.WithSubtypes(CardSubtype.Beast),
            "Dwarf" or "Dwarves" => source.WithSubtypes(CardSubtype.Dwarf),
            "Merfolk" => source.WithSubtypes(CardSubtype.Merfolk),
            "Rogue" or "Rogues" => source.WithSubtypes(CardSubtype.Rogue),
            "Wizard" or "Wizards" => source.WithSubtypes(CardSubtype.Wizard),
            "Gate" or "Gates" => source.WithType(CardType.Land).WithSubtypes(CardSubtype.Gate),
            "snow land" or "snow lands" => source.WithType(CardType.Land).WithSupertype(CardSupertype.Snow),
            _ => source.WithSubtypes(CardSubtype.Golem),
        };
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you, foe) = (scene.Game, scene.You, scene.Game.Bob);
        var original = (LineReading)scene.Facts[Original]!;
        var parts = Parts(original);
        var ask = Ask.Of(parts[1]);
        var picks = Ask.Of(Parts(node)[1]).Count;
        var builder = SourceOf(Host(original).Name, ask.Noun);
        if (!omitLine) builder.WithAbility((ActivatedAbilityDef)Family.Define(node)!.Value.Single());
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(builder.Build(), you));
        // {T} needs a source that has been there; a cost that taps others does not (CR 302.6).
        if (ask.TapsSource) source.ClearSummoningSickness();

        // One more than the cost needs, all new this turn.
        var fodder = Enumerable.Range(0, ask.Count + 1).Select(i => TapNouns.Fodder(game, you, ask.Noun, i)).ToArray();
        var self = parts[2] == "this";
        var subject = self ? source : (Permanent)game.Place(foe, "Hill Giant");
        var bystander = (Permanent)game.Place(foe, "Grizzly Bears");
        scene.Facts["source"] = source;
        scene.Facts["fodder"] = fodder;
        scene.Facts["subject"] = subject;
        scene.Facts["bystander"] = bystander;
        scene.Facts["power"] = (subject.GetEffectivePower(), subject.GetEffectiveToughness());
        scene.Facts["taps"] = game.Record<PermanentTappedEvent>();
        if (ask.Mana.Length > 0) ManaPayment.Add(game, you, ManaPayment.Pay(ask.Mana, 0, 0).Units);

        if (source.Abilities.OfType<ActivatedAbility>().SingleOrDefault() is { } activation)
        {
            scene.Facts["sorcery"] = activation.IsSorcerySpeed;
            // Prefer the new permanents, so a source that may pay too is left alone and what was offered is on record.
            game.Script(you).QueueChoice(candidates =>
            {
                scene.Facts["offered"] = candidates.Cast<Permanent>().ToArray();
                return [.. candidates.Cast<Permanent>().OrderBy(c => ReferenceEquals(c, source) ? 1 : 0).Take(picks)];
            });
            await game.ActivateAsync(you, activation, self ? [] : [subject]);
        }

        game.Script(you).DiscardQueuedAnswers();
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var parts = Parts((LineReading)scene.Facts[Original]!);
        var ask = Ask.Of(parts[1]);
        var source = (Permanent)scene.Facts["source"]!;
        var fodder = (Permanent[])scene.Facts["fodder"]!;
        var subject = (Permanent)scene.Facts["subject"]!;
        var bystander = (Permanent)scene.Facts["bystander"]!;

        // What the cost may tap: the new permanents, and the source when it is one of them and nothing excludes it.
        var sourceMayPay = !ask.Another && !ask.TapsSource && TapNouns.Names(ask.Noun, source);
        scene.Facts.Should().ContainKey("offered", "there is one permanent more than the cost needs");
        ((Permanent[])scene.Facts["offered"]!).Should().BeEquivalentTo(sourceMayPay ? [.. fodder, source] : fodder);

        var taps = (IReadOnlyList<PermanentTappedEvent>)scene.Facts["taps"]!;
        fodder.Count(f => f.IsTapped).Should().Be(ask.Count);
        source.IsTapped.Should().Be(ask.TapsSource);
        taps.Should().HaveCount(ask.Count + (ask.TapsSource ? 1 : 0));
        scene.You.ManaPool.Total.Should().Be(0);
        ((bool)scene.Facts["sorcery"]!).Should().Be(parts.Length == 5 && parts[4] == "Activate only as a sorcery.");

        var (power, toughness) = ((int, int))scene.Facts["power"]!;
        if (parts[0] == "pump")
        {
            var change = parts[3].Split('/');
            (subject.GetEffectivePower(), subject.GetEffectiveToughness()).Should().Be(
                (power + int.Parse(change[0], System.Globalization.CultureInfo.InvariantCulture),
                    toughness + int.Parse(change[1], System.Globalization.CultureInfo.InvariantCulture)));
        }
        else
        {
            CombatAbilities.HasKeyword(subject, Keyword(parts[3])).Should().BeTrue();
            CombatAbilities.HasKeyword(bystander, Keyword(parts[3])).Should().BeFalse("one object gets the keyword (CR 611.2c)");
        }

        (bystander.GetEffectivePower(), bystander.GetEffectiveToughness()).Should().Be((2, 2));
    }

    // The keyword as the engine names it: the printed words with a capital.
    private static string Keyword(string printed) => char.ToUpperInvariant(printed[0]) + printed[1..];

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = Parts(node);
        LineReading With(int at, string value)
        {
            var copy = parts.ToArray();
            copy[at] = value;
            return node with { Parameters = string.Join(';', copy) };
        }

        var ask = Ask.Of(parts[1]);
        var tap = parts[1].Split(", ").Single(part => part.StartsWith("Tap ", StringComparison.Ordinal));
        string WithTap(int count, bool another, string noun) => parts[1].Replace(tap, "Tap " + (count, another) switch
        {
            (1, false) => "an",
            (1, true) => "another",
            _ => Count(count) + (another ? " other" : ""),
        } + $" untapped {noun} you control", StringComparison.Ordinal);

        // One more or one fewer to tap, in the noun's other number.
        var changed = ask.Count == 1 ? 2 : ask.Count - 1;
        yield return With(1, WithTap(changed, ask.Another, TapNouns.Number(ask.Noun, ask.Count == 1)));
        // A source tapped by its own {T} is excluded either way (CR 107.5), so there "another" changes nothing.
        if (!ask.TapsSource) yield return With(1, WithTap(ask.Count, !ask.Another, ask.Noun));
        yield return With(1, WithTap(ask.Count, ask.Another, TapNouns.Number("enchantment", ask.Count > 1)));
        yield return With(1, "{1}, " + parts[1]);
        yield return parts[0] == "pump"
            ? With(3, parts[3].StartsWith("+2/", StringComparison.Ordinal) ? "+3/" + parts[3].Split('/')[1] : "+2/" + parts[3].Split('/')[1])
            : With(3, parts[3] == "vigilance" ? "trample" : "vigilance");
        yield return With(2, parts[2] == "this" ? "target creature" : "target artifact creature");
        yield return parts.Length == 4
            ? node with { Parameters = node.Parameters + ";Activate only as a sorcery." }
            : node with { Parameters = string.Join(';', parts.Take(4)) };
    }

    private static string Count(int count) => count switch { 2 => "two", 3 => "three", 4 => "four", 5 => "five",
        _ => throw new ArgumentOutOfRangeException(nameof(count)) };
}
