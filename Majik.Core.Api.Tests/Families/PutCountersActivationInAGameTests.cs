using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "[costs]: Put N +1/+1 counters on [this, a target, a group, or the enchanted creature].": every card that prints it has
/// its ability activated in a real game at two and four seats (CR 602.2b, 608.2c, 122.6). The same games play
/// named markers placed on one announced permanent. Each recipient gets one
/// placement, so a replacement applies once for it (CR 614.16), and a prohibition stops it (CR 614.17).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(FamilyName)]
public sealed class PutCountersActivationInAGameTests
{
    private const string FamilyName = "put-counters-activation";

    public enum Rule
    {
        Plain,
        Doubled,
        Prohibited,
    }

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(FamilyName);

    public static IPlaysLine LineGame { get; } = new CardLineGame(async (card, lines) =>
    {
        foreach (var line in lines)
            foreach (var seats in new[] { 2, 4 })
                foreach (var rule in Enum.GetValues<Rule>())
                    await new PutCountersActivationInAGameTests().EveryCard_PutsItsCountersOnItsRecipients(card, line.Line, seats, rule);
    });

    /// <summary>The cards whose definition holds the ability each line is read as. A card with a factory, or a definition
    /// written another way, keeps the proof it has.</summary>
    public static bool Selects(CardEntity card)
    {
        if (NamedCardFactory.DeclaredDefinitionOf(card.Name) is not { } definition) return false;
        var reader = new PutCountersActivationFamily();
        var held = definition.Faces.SelectMany(face => face.Abilities).ToList();
        return PrintedLines.Of(card).Select(line => reader.Read(card, line.RecordText)).OfType<LineReading>()
            .All(reading => held.Contains(reader.Define(reading)!.Value[0]));
    }

    public static TheoryData<string, int, int, Rule> Lines()
    {
        var data = new TheoryData<string, int, int, Rule>();
        foreach (var name in Family.PlayedCards())
            foreach (var line in Family.LinesOf(name))
                foreach (var seats in new[] { 2, 4 })
                    foreach (var rule in Enum.GetValues<Rule>())
                        data.Add(name, line.Line, seats, rule);
        return data;
    }

    [Theory]
    [MemberData(nameof(Lines))]
    public async Task EveryCard_PutsItsCountersOnItsRecipients(string name, int line, int seats, Rule rule)
    {
        var frame = (ActivatedAbilityDef)Family.Define(Family.LinesOf(name).Single(found => found.Line == line).Reading)!.Value[0];
        var put = (EffectDef.PutCounters)frame.Effect;
        using var game = NewGame(seats);
        var source = Table.Of(game).Put(name);

        var words = Family.LinesOf(name).Single(found => found.Line == line).Text;
        var needsEntry = words.Contains(EntryHistoryPhrase.ShortRelativeClause, StringComparison.Ordinal)
            || words.Contains(EntryHistoryPhrase.LongRelativeClause, StringComparison.Ordinal);
        // Changeling fulfills any required creature type and fails any excluded type (CR 702.73a).
        var excludesSubtype = Regex.IsMatch(words, @"\btarget non-[A-Z][a-z]+ creature\b");
        var recipientName = words.Contains("colorless creature", StringComparison.Ordinal) ? "Memnite"
            : excludesSubtype ? "Grizzly Bears" : "Woodland Changeling";
        var mine = await Recipient(game, game.Alice, recipientName, needsEntry);
        var other = await Recipient(game, game.Alice, recipientName, needsEntry);
        var theirs = await Recipient(game, game.Bob, recipientName, needsEntry);
        using (game.Game.EnterScope())
            foreach (var creature in new[] { mine, other, theirs })
                Qualify(creature, words);
        if (put.Who is Affected.AttachedHost)
            using (game.Game.EnterScope())
                source.AttachTo(mine);
        var size = put.Counter == CounterType.PlusOnePlusOne;
        if (rule == Rule.Doubled) game.Place(game.Alice, size ? "Hardened Scales" : "Doubling Season");
        if (rule == Rule.Prohibited) game.Place(game.Alice, "Solemnity");

        if (frame.Timing.If is ConditionDef.CountAtLeast
            { Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.InstantOrSorcerySpellsCast
                or QuantityDef.TurnFact.OpponentLifeLost } })
        {
            var instant = game.Place(game.Alice, "Shock", ZoneType.Hand);
            game.AddMana(game.Alice, "R");
            (await game.CastAsync(game.Alice, instant, game.Bob)).Should().BeTrue();
            await game.ResolveAsync();
        }
        var named = new List<Permanent>();
        var sacrificed = Arrange(game, source, frame, named);
        Permanent target = mine;
        if (!size && put.Who is Affected.Target)
        {
            var artifact = (Permanent)game.Place(game.Alice, "Sol Ring");
            using (game.Game.EnterScope())
                artifact.AddSubtype(CardSubtype.Spacecraft);
            named.Add(artifact);
            target = TargetEvaluator.Candidates(frame.Targets[0], game.Context(game.Alice), new TargetChooser(game.Alice, source))
                .OfType<Permanent>().First(p => p.Controller == game.Alice && p != source);
        }

        var before = new[] { source, mine, other, theirs }.Concat(named)
            .ToDictionary(p => p, p => p.Counters.Count(put.Counter));
        if (needsEntry)
        {
            var earlier = (Permanent)game.Place(game.Alice, recipientName);
            before.Add(earlier, earlier.Counters.Count(put.Counter));
            if (put.Who is Affected.Target)
                TargetEvaluator.Candidates(frame.Targets[0], game.Context(game.Alice), new TargetChooser(game.Alice, source))
                    .Should().NotContain(earlier, "the target must have entered this turn");
        }
        if (excludesSubtype)
        {
            var changeling = await Recipient(game, game.Alice, "Woodland Changeling", needsEntry);
            using (game.Game.EnterScope())
                Qualify(changeling, words);
            TargetEvaluator.Candidates(frame.Targets[0], game.Context(game.Alice), new TargetChooser(game.Alice, source))
                .Should().NotContain(changeling, "changeling has the excluded creature type (CR 702.73a)");
        }
        var placements = game.Record<Majik.Core.Events.CounterAddedEvent>();

        var targets = put.Who is Affected.Target ? new object[] { target } : [];
        (await game.ActivateAsync(game.Alice, Ability(source, frame), targets)).Should().BeTrue();
        CostsArePaid(game, source, frame, sacrificed);
        placements.Should().BeEmpty("the counters wait for the ability to resolve");

        Permanent[] recipients = put.Who switch
        {
            Affected.ThisObject => [source],
            Affected.Target => [target],
            Affected.AttachedHost => [mine],
            Affected.Each when needsEntry => words.Contains(" you control", StringComparison.Ordinal)
                ? [mine, other] : [mine, other, theirs],
            // The permanents tapped for the cost are of the group as well ("each Merfolk you control").
            _ => [.. Group(words, source, mine, other), .. named],
        };
        // Lethal counters can remove a valid recipient during the next state-based check (CR 704.5f).
        recipients = [.. recipients.Where(p => p.Zone == ZoneType.Battlefield && !ReferenceEquals(p, sacrificed))];
        await game.ResolveAsync();
        var each = rule switch
        {
            Rule.Prohibited => 0,
            Rule.Doubled => size ? put.Count + 1 : 2 * put.Count,
            _ => put.Count,
        };

        foreach (var (permanent, had) in before)
        {
            if (permanent.Zone != ZoneType.Battlefield) continue;
            // Both replacements look at what their controller controls. Hardened Scales also requires a creature (CR 614.16).
            var outsideReplacement = rule == Rule.Doubled && (permanent.Controller != game.Alice || size && permanent is not Creature);
            var gets = outsideReplacement ? put.Count : each;
            var spent = ReferenceEquals(permanent, source) ? Removed(frame, put.Counter) : 0;
            (permanent.Counters.Count(put.Counter) - had + spent).Should().Be(recipients.Contains(permanent) ? gets : 0, permanent.Name);
        }

        placements.Select(placement => placement.Target).Should().BeEquivalentTo(rule == Rule.Prohibited ? [] : recipients,
            "each recipient gets one placement even if its new toughness is zero");
    }

    private static int Removed(ActivatedAbilityDef frame, CounterType kind) => frame.Costs.OfType<CostDef.RemoveCounters>()
        .Where(cost => cost.Counter == kind).Sum(cost => cost.Count);

    // CR 601.2h, 602.2b: every cost is paid by the time the ability is on the stack, before anyone can answer.
    private static void CostsArePaid(TestGame game, Permanent source, ActivatedAbilityDef frame, Permanent? sacrificed)
    {
        game.Services.Stack.IsEmpty.Should().BeFalse();
        foreach (var cost in frame.Costs)
            switch (cost)
            {
                case CostDef.TapSelf when source.Zone == ZoneType.Battlefield: source.IsTapped.Should().BeTrue(); break;
                case CostDef.SacrificeSelf: source.Zone.Should().Be(ZoneType.Graveyard); break;
                case CostDef.Sacrifice: sacrificed!.Zone.Should().Be(ZoneType.Graveyard); break;
                case CostDef.Discard: game.Alice.Zones.Hand.Count.Should().Be(0); break;
                case CostDef.TapPermanents tap:
                    game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsTapped).Should().Be(tap.Count);
                    break;
                case CostDef.Mana mana:
                    game.Alice.ManaPool.Total.Should().Be(36 - Majik.Core.ValueObjects.ManaCost.Parse(mana.Cost).TotalValue);
                    break;
            }
    }

    // "Each other ..." leaves the source out, and a group asked for something the source has not got does too.
    private static Permanent[] Group(string words, Permanent source, Permanent mine, Permanent other) =>
        words.Contains("each other ", StringComparison.Ordinal) || words.Contains("control with ", StringComparison.Ordinal)
            || source is not Creature || ExcludesSourceBySubtype(words, source) ? [mine, other] : [source, mine, other];

    private static bool ExcludesSourceBySubtype(string words, Permanent source)
    {
        var match = Regex.Match(words, @"each ([A-Z][a-z]+) you control");
        return match.Success && Enum.TryParse<Majik.Core.Cards.Types.CardSubtype>(match.Groups[1].Value, out var subtype)
            && !CurrentCharacteristics.HasSubtype(source, subtype);
    }

    private static void Qualify(Permanent creature, string words)
    {
        if (words.Contains("artifact creature", StringComparison.OrdinalIgnoreCase)) creature.AddCardType(Majik.Core.Cards.Types.CardType.Artifact);
        foreach (var (asked, counter) in new[]
        {
            ("with flying", CounterType.Flying), ("with lifelink", CounterType.Lifelink), ("with menace", CounterType.Menace),
            ("with trample", CounterType.Trample), ("with vigilance", CounterType.Vigilance),
            ("with a +1/+1 counter on it", CounterType.PlusOnePlusOne),
        })
            if (words.Contains(asked, StringComparison.Ordinal)) creature.Counters.Add(counter, 1);
    }

    /// <summary>What the costs take. The permanent the caster sacrifices, if any.</summary>
    private static Permanent? Arrange(TestGame game, Permanent source, ActivatedAbilityDef frame, List<Permanent> named)
    {
        Permanent? fodder = null;
        foreach (var removal in frame.Costs.OfType<CostDef.RemoveCounters>())
        {
            var extra = source is Creature && removal.Counter == CounterType.PlusOnePlusOne ? 1 : 0;
            var shortfall = removal.Count + extra - source.Counters.Count(removal.Counter);
            if (shortfall > 0) source.Counters.Add(removal.Counter, shortfall);
        }
        game.AddMana(game.Alice, "WWWWWWUUUUUUBBBBBBRRRRRRGGGGGGCCCCCC");
        foreach (var cost in frame.Costs)
        {
            if (cost is CostDef.Sacrifice sacrifice)
            {
                var noun = ActivationCostGame.SacrificingOther().Match("Sacrifice " + sacrifice.Noun).Groups["noun"].Value;
                using (game.Game.EnterScope()) fodder = TapNouns.Fodder(game, game.Alice, noun, 0);
                var offered = fodder;
                game.Script(game.Alice).QueueChoice(legal => [legal.Single(candidate => ReferenceEquals(candidate, offered))]);
            }
            else if (cost is CostDef.Discard)
            {
                game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
            }
            else if (cost is CostDef.TapPermanents tap)
            {
                if (TapNouns.Names(tap.Noun, (Permanent)game.Place(game.Alice, "Ornithopter")))
                    for (var i = 1; i < tap.Count; i++) game.Place(game.Alice, "Ornithopter");
                else
                {
                    // A named kind ("Merfolk"): as many of it as the words count, and those are the ones tapped.
                    for (var i = 0; i < tap.Count; i++) named.Add(TapNouns.Fodder(game, game.Alice, tap.Noun, i));
                    game.Script(game.Alice).QueueChoice(legal => [.. legal.Where(candidate => named.Contains(candidate))]);
                }
            }
        }

        return fodder;
    }

    private static ActivatedAbility Ability(Permanent source, ActivatedAbilityDef frame) =>
        source.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Definition is ActivatedAbilityDef held
            && held.Costs == frame.Costs && held.Effect == frame.Effect && held.Timing == frame.Timing);

    private static TestGame NewGame(int seats) =>
        Table.New(deck: ["Plains", "Plains", "Plains", "Plains"], atLeast: seats);

    private static async Task<Permanent> Recipient(TestGame game, Majik.Core.Players.Player player, string name, bool needsEntry) =>
        needsEntry ? (Permanent)await game.EnterAsync(player, name) : (Permanent)game.Place(player, name);
}
