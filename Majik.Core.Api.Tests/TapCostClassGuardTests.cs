using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #4485 — the class guard for costs that tap untapped permanents the player
/// chooses: every card in the pool that prints crew or saddle, and every
/// implemented card with another such cost, is offered at a priority prompt when
/// the cost can be paid and not offered when it cannot.
/// </summary>
[Trait("Category", "Guard")]
public sealed class TapCostClassGuardTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    // Not implemented cards the keyword is not bound on:
    // Unlicensed Hearse — its power and toughness are a characteristic-defining
    // ability the engine does not have, so there is nothing to crew it into.
    // Luxurious Locomotive — "Crew 1. Activate only once each turn."
    private static readonly HashSet<string> Unbound = ["Unlicensed Hearse", "Luxurious Locomotive"];

    private static IEnumerable<(string Name, string Keyword, int Number, CardEntity Entity)> CrewAndSaddleCards() =>
        from entity in Repo.Search(null, implementedOnly: false, int.MaxValue)
        let match = Regex.Match(entity.OracleText ?? "", @"^(Crew|Saddle) (\d+)\b", RegexOptions.Multiline)
        // A row a data refresh added with no definition is refused: no game uses it.
        where match.Success && (entity.JoinedPool is null || CardImplementation.IsImplementedInFull(entity.Name, out _))
        select (entity.Name, match.Groups[1].Value, int.Parse(match.Groups[2].Value), entity);

    private static Func<PromptDto, GameCommand?> InMain(LiveTable t, params Func<PromptDto, GameCommand?>[] steps)
    {
        var next = 0;
        return p =>
        {
            if (next >= steps.Length || !t.AliceTurn || !t.IsMain || t.StackCount > 0
                || t.Facade.LiveStack.BeingCast.Count > 0) return null;
            return steps[next++](p);
        };
    }

    [Fact]
    public async Task Rule702_122_702_171_EveryVehicleAndMountIsOfferedWhenPayable_AndResolves()
    {
        var failures = new List<string>();
        var cards = CrewAndSaddleCards().Where(c => !Unbound.Contains(c.Name)).ToList();
        cards.Should().HaveCountGreaterThan(150, "the pool has Vehicles and Mounts");

        foreach (var (name, keyword, number, entity) in cards)
        {
            var label = $"{keyword} {number}";

            // Unpayable: one power short. No artifact creatures: Salvation Engine gives those +2/+2.
            var shortTable = LiveTable.Create(
                new Seat(Battlefield: [name, .. Enumerable.Repeat("Eager Cadet", number - 1)]), new Seat());
            var shortCard = (Permanent)shortTable.In(shortTable.Alice, ZoneType.Battlefield, name);
            var shortAbility = shortCard.Abilities.OfType<ActivatedAbility>().FirstOrDefault(a => a.Label == label);
            if (shortAbility is null) { failures.Add($"{name}: no {label} ability"); continue; }
            var offeredShort = false;
            await shortTable.RunAsync(InMain(shortTable, p =>
            {
                offeredShort = Offers(p, shortCard, shortAbility);
                return null;
            }));
            if (offeredShort) failures.Add($"{name}: {label} offered with {number - 1} power");

            // Payable: activate it and see what it became.
            var t = LiveTable.Create(new Seat(Battlefield: [name, "Craw Wurm", "Craw Wurm"]), new Seat());
            var card = (Permanent)t.In(t.Alice, ZoneType.Battlefield, name);
            CountedSizeGame.BalanceLifePenalty(entity, card);
            // A position's permanents are placed, not entered: a printed 0/0
            // that enters with counters needs one to stay.
            if (entity.Toughness == "0") card.Counters.Add(CounterType.PlusOnePlusOne, 1);
            var ability = card.Abilities.OfType<ActivatedAbility>().First(a => a.Label == label);
            var offered = false;
            string? outcome = null;
            await t.RunAsync(InMain(t,
                p =>
                {
                    offered = Offers(p, card, ability);
                    return offered ? new ActivateAbilityCommand(card.InstanceId, ability.Id) : null;
                },
                _ =>
                {
                    if (t.Alice.Zones.Battlefield.GetCards().Count(c => c is Permanent { IsTapped: true }) == 0)
                        outcome = "nothing was tapped";
                    else if (keyword == "Saddle")
                        outcome = CrewAndSaddle.IsSaddled(card) ? null : "not saddled";
                    else if (!t.Facade.ContinuousEffects.EffectiveTypes(card).Contains(CardType.Creature))
                        outcome = "not a creature";
                    else if (int.TryParse(entity.Power, out var power) && card.GetEffectivePower() != power)
                        outcome = $"power {card.GetEffectivePower()}, printed {power}";
                    return null;
                }));
            if (!offered) failures.Add($"{name}: {label} not offered with 12 power");
            else if (outcome is not null) failures.Add($"{name}: {outcome}");
            failures.AddRange(t.Problems.Select(x => $"{name}: {x}"));
        }

        failures.Should().BeEmpty();
    }

    private static bool Offers(PromptDto p, Permanent card, ActivatedAbility ability) =>
        p.LegalActions!.ActivatableAbilities.Any(a => a.PermanentInstanceId == card.InstanceId && a.AbilityId == ability.Id);

    /// <summary>A card with another tap cost: a board on which it can be paid,
    /// and one on which it is one permanent short. Null where the source pays the
    /// whole cost itself, so no board is short.</summary>
    private sealed record TapCard(string Name, string[] Payable, string[]? Short, ZoneType Zone = ZoneType.Battlefield,
        bool CreatureDied = false, string? PrintedLine = null, bool ArtifactTarget = false, bool SpellTarget = false);

    // CR 602.2b, 601.2h. Read the tap/untap lines independently of the built costs. A matching
    // source can pay once, unless "another" excludes it or the tap symbol already uses it.
    private static IEnumerable<TapCard> PrintedTapCostBoards()
    {
        foreach (var card in Repo.SearchWithRules())
        foreach (var line in (card.OracleText ?? "").Split('\n'))
        {
            var match = Regex.Match(line,
                @"^(?:\{(?<mana>\d+)\}, )?(?<self>\{T\}, )?Tap (?<amount>an|another|two|three|four|five) untapped (?<kind>artifact|white creature|creature|Cleric|Human|Octopus|Soldier|Spirit|Wizard)s? you control: (?:(?:Tap|Untap|Destroy|Exile) target (?<target>[^.]+)|Prevent all damage target (?<dealer>creature|spell) would deal this turn\.)");
            if (!match.Success) continue;
            var amount = match.Groups["amount"].Value;
            var kind = match.Groups["kind"].Value;
            var needed = amount switch { "two" => 2, "three" => 3, "four" => 4, "five" => 5, _ => 1 };
            if (!match.Groups["self"].Success && amount != "another"
                && card.TypeLine.Split(' ').Contains(kind, StringComparer.OrdinalIgnoreCase)) needed--;
            var payer = kind switch { "artifact" or "creature" => "Memnite", "white creature" => "Eager Cadet", _ => "Woodland Changeling" };
            var mana = match.Groups["mana"].Success ? int.Parse(match.Groups["mana"].Value) : 0;
            string[] Board(int count) => [.. Enumerable.Repeat(payer, count), .. Enumerable.Repeat("Wastes", mana)];
            yield return new(card.Name, Board(needed), needed == 0 ? null : Board(needed - 1),
                PrintedLine: match.Groups["dealer"].Success ? TapLineText(line) : null,
                ArtifactTarget: match.Groups["target"].Value == "artifact or enchantment",
                SpellTarget: match.Groups["dealer"].Value == "spell");
        }
    }

    private static readonly TapCard[] Activated = [.. PrintedTapCostBoards(), .. FixtureBoards("tap.activated")];

    // Mana abilities are listed once per permanent, so these are read off the
    // ability itself.
    private static readonly TapCard[] Mana = FixtureBoards("tap.mana");

    private static TapCard[] FixtureBoards(string group)
    {
        var rows = GuardExpectations.Rows(group).ToArray();
        if (rows.Length == 0) throw new InvalidOperationException($"No {group} row. {TapFixtureFormat}");
        var boards = new List<(TapCard Card, int Order)>();
        var keys = new HashSet<(string Name, string? Line)>();
        foreach (var row in rows)
        {
            var (name, line) = FixtureKey(row.Key);
            if (row.Value.ValueKind != JsonValueKind.Array || row.Reason is not null
                || row.Value.EnumerateArray().ToArray() is not [var payable, var shortBoard, var zone, var died, var order]
                || zone.ValueKind != JsonValueKind.String
                || zone.GetString() is not (nameof(ZoneType.Battlefield) or nameof(ZoneType.Graveyard))
                || group == "tap.mana" && (line is not null || zone.GetString() != nameof(ZoneType.Battlefield))
                || died.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || order.ValueKind != JsonValueKind.Number || !order.TryGetInt32(out var position) || position <= 0
                || !keys.Add((name, line)))
                throw new InvalidOperationException($"Invalid tap board {row.Key}. {TapFixtureFormat}");

            boards.Add((new(name, Payers(payable), shortBoard.ValueKind == JsonValueKind.Null ? null : Payers(shortBoard),
                Enum.Parse<ZoneType>(zone.GetString()!), died.GetBoolean(), line), position));
        }

        return boards.OrderBy(board => board.Order).ThenBy(board => board.Card.Name, StringComparer.Ordinal)
            .ThenBy(board => board.Card.PrintedLine, StringComparer.Ordinal).Select(board => board.Card).ToArray();
    }

    private static (string Name, string? Line) FixtureKey(string key)
    {
        if (!key.StartsWith('[')) return (key, null);

        var (name, line) = GuardExpectations.Pair(key);
        return (name, TapLineText(line));
    }

    private static string TapLineText(string text) => LineText.Bare(text).TrimEnd('.');

    private static string[] Payers(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            var payers = value.EnumerateArray().ToArray();
            if (payers.All(payer => payer.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(payer.GetString())))
                return payers.Select(payer => payer.GetString()!).ToArray();
        }
        throw new InvalidOperationException($"Expected an array of payer names. {TapFixtureFormat}");
    }

    private static string TapFixtureFormat =>
        GuardExpectations.Format("tap.activated or tap.mana",
            """tap.activated | Adaptive Gemguard | [["Memnite"],[],"Battlefield",false,10]""")
        + " The value is [permanents beside the card with which the cost can be paid, ones with which it is one permanent short "
        + "(the card itself may count towards the cost; null when it pays alone), the card's zone, whether a creature died this turn, game order]."
        + """ Use ["Card Name","printed activated line"] as the key for a separate line. """
        + "The last number is the game order. Choose a positive number near the neighboring boards; equal numbers sort by key.";

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    public void EveryImplementedCardWithATapCostIsListed()
    {
        var printed = CardFilter.Current.Of(Repo.SearchWithRules(), card => card.Name)
            .Select(card => (Card: card, Lines: (card.OracleText ?? "").Split('\n').Where(IsTapCostLine).ToArray()))
            .Where(entry => entry.Lines.Length != 0 && !PrintedZoneAbilityLinesInAGameTests.PlaysGraveyardReturnTapCost(entry.Card))
            .Select(entry => (entry.Card.Name, entry.Lines))
            .ToList();
        var activated = Activated.Select(card => (card.Name, card.PrintedLine)).ToHashSet();
        var mana = Mana.Select(card => card.Name).ToHashSet(StringComparer.Ordinal);
        var missing = new List<string>();

        foreach (var (name, lines) in printed)
        {
            var definition = NamedCardFactory.DeclaredDefinitionOf(name);
            // Spell prices (CR 118.8, 601.2h, 702.34a) cannot stand in for an activated price (CR 602.2b).
            var castLines = lines.Count(IsAdditionalCastCost);
            var flashbackLines = lines.Count(IsFlashback);
            if ((castLines > 0 || flashbackLines > 0) && !HasSpellTapCost(name, definition, castLines, flashbackLines))
                missing.Add($"{name}: the printed spell cost needs a typed required or flashback tap cost");

            var tapLine = 0;
            foreach (var line in lines.Where(line => !IsAdditionalCastCost(line) && !IsFlashback(line)))
            {
                if (line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].StartsWith(" Add ", StringComparison.Ordinal))
                {
                    if (!mana.Contains(name) && definition?.Faces.Any(face => face.Abilities.Any(ability =>
                        ability is TapManaDef { MaterialCost: CostDef.TapPermanents })) != true)
                        missing.Add($"{name}: {line}");
                    continue;
                }
                var words = TapLineText(line);
                tapLine++;
                if (!activated.Contains((name, words)) && !(tapLine == 1 && activated.Contains((name, null))))
                    missing.Add($"{name}: {line}");
            }
        }

        missing.Should().BeEmpty(TapFixtureFormat);
    }

    /// <summary>The one installed ability a board tests. A board is payable when its ability is offered, so a board
    /// that could be satisfied by either of two would not say which one works.</summary>
    internal static ActivatedAbility[] TapAbilitiesFor(IEnumerable<ActivatedAbility> abilities, string name, string? line)
    {
        var matching = abilities.Where(ability => ability.Costs.OfType<ITapChoiceCost>().Any()
                && (line is null || (ability.Label is { } label && TapLineText(label) == line)))
            .ToArray();
        if (matching.Length != 1)
            throw new InvalidOperationException($"{name}: {matching.Length} installed tap abilities for "
                + $"{line ?? "a row with the card's name only"}, and a board tests one. Give each printed line its own row. "
                + TapFixtureFormat);
        return matching;
    }

    private static bool IsAdditionalCastCost(string line) => line.StartsWith("As an additional cost", StringComparison.Ordinal);
    private static bool IsFlashback(string line) => line.StartsWith("Flashback", StringComparison.Ordinal);

    internal static bool HasSpellTapCost(string name, CardDefinition? definition, int castLines, int flashbackLines)
    {
        if (definition is null)
            return castLines == 0 && flashbackLines == 1 && name == BattleScreechFactory.CardName
                && NamedSpellDefinitions.TryGetAdapted(name, out _);

        return definition.Faces.Sum(face => CastWayDef.RequiredOf(face)?.Costs.Count(cost => cost is CostDef.TapPermanents
            || cost is CostDef.CastChoice choice && choice.Options.OfType<CostDef.TapPermanents>().Any()) ?? 0) >= castLines
            && definition.Faces.Sum(face => face.Abilities.OfType<FlashbackDef>()
                .Sum(flashback => flashback.Costs.OfType<CostDef.TapPermanents>().Count())) >= flashbackLines;
    }

    private static bool IsTapCostLine(string line)
    {
        var colon = line.IndexOf(':', StringComparison.Ordinal);
        var cost = colon >= 0 ? line[..colon]
            : line.StartsWith("Flashback", StringComparison.Ordinal)
              || line.StartsWith("As an additional cost", StringComparison.Ordinal) ? line : "";
        return Regex.IsMatch(cost, @"\btap (an?|another|two|three|four|five|x|any number of) (other )?untapped\b",
            RegexOptions.IgnoreCase);
    }

    [Fact]
    public async Task EveryActivatedTapCostIsOfferedOnlyWhenItCanBePaid()
    {
        var failures = new List<string>();
        foreach (var card in Activated)
        {
            foreach (var (board, expected) in Boards(card))
            {
                var t = Table(card.Name, board, card.Zone, card.ArtifactTarget, card.SpellTarget);
                var source = (Permanent)t.In(t.Alice, card.Zone, card.Name);
                if (source.HasSubtype(CardSubtype.Aura))
                    using (t.Facade.Game.EnterScope())
                        source.AttachTo((Permanent)t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears"));
                var ids = TapAbilitiesFor(source.Abilities.OfType<ActivatedAbility>(), card.Name, card.PrintedLine)
                    .Select(a => a.Id).ToHashSet();
                if (card.CreatureDied)
                    t.Facade.EventBus.Subscribe<Majik.Core.Events.StepStartedEvent>(step =>
                    {
                        if (step.Player == t.Alice && step.StepType == Majik.Core.StateMachine.StepStateType.PreCombatMain)
                            using (t.Facade.Game.EnterScope())
                                t.Facade.Game.Services.Zones.MoveCard(t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears"),
                                    ZoneType.Battlefield, ZoneType.Graveyard);
                    });
                bool? offered = null;
                GameCommand? Observe(PromptDto p)
                {
                    offered = p.LegalActions!.ActivatableAbilities.Any(a =>
                        a.PermanentInstanceId == source.InstanceId && ids.Contains(a.AbilityId));
                    return null;
                }
                if (card.SpellTarget)
                {
                    var spell = t.In(t.Alice, ZoneType.Hand, "Shock");
                    var cast = false;
                    await t.RunAsync(p =>
                    {
                        if (!t.AliceTurn || !t.IsMain || offered.HasValue) return null;
                        if (t.StackCount > 0) return Observe(p);
                        if (cast) return null;
                        cast = true;
                        return LiveTable.Cast(spell);
                    });
                    failures.AddRange(t.Problems);
                }
                else await t.RunAsync(InMain(t, Observe));
                if (offered != expected)
                    failures.Add($"{card.Name}: offered={offered} with [{string.Join(", ", board)}]");
            }
        }

        failures.Should().BeEmpty(TapFixtureFormat);
    }

    // CR 302.6, 602.2b: a tap symbol needs a ready source, but the two other creatures may have just entered.
    [Trait("ReleaseCohort", "check")]
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThePriestsMorbidCostTapsNewCreaturesAndNeverCountsThePriestTwice(int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        var priest = (Permanent)game.Place(game.Alice, "Skirsdag High Priest");
        var ability = Assert.Single(priest.Abilities.OfType<ActivatedAbility>());
        var first = (Permanent)await game.EnterAsync(game.Alice, "Memnite");
        var victim = game.Place(game.Bob, "Grizzly Bears");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();
        game.Leave(victim, ZoneType.Graveyard);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();
        priest.IsTapped.Should().BeFalse();
        first.IsTapped.Should().BeFalse();
        var second = (Permanent)await game.EnterAsync(game.Alice, "Ornithopter");
        var spare = (Permanent)await game.EnterAsync(game.Alice, "Eager Cadet");
        game.Script(game.Alice).QueueChoice(candidates =>
        {
            candidates.Should().BeEquivalentTo(new object[] { first, second, spare });
            return [first, second];
        });

        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        new[] { priest, first, second }.Should().OnlyContain(card => card.IsTapped);
        spare.IsTapped.Should().BeFalse();
        IEnumerable<Permanent> Demons() => game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken);
        Demons().Should().BeEmpty();
        await game.ResolveAsync();
        var demon = Demons().Should().ContainSingle().Subject;
        demon.HasSubtype(CardSubtype.Demon).Should().BeTrue();
        (demon.GetEffectivePower(), demon.GetEffectiveToughness()).Should().Be((5, 5));
        Majik.Core.Combat.CombatAbilities.HasFlying(demon).Should().BeTrue();
    }

    [Fact]
    public async Task EveryManaAbilityTapCostCanBeActivatedOnlyWhenItCanBePaid()
    {
        var failures = new List<string>();
        foreach (var card in Mana)
        {
            foreach (var (board, expected) in Boards(card))
            {
                var t = Table(card.Name, board);
                var source = (Permanent)t.In(t.Alice, ZoneType.Battlefield, card.Name);
                bool? usable = null;
                await t.RunAsync(InMain(t, _ =>
                {
                    usable = source.Abilities.OfType<ManaAbility>()
                        .Any(a => a.ExtraCost?.Other?.StartsWith("Taps", StringComparison.Ordinal) == true && a.CanActivate());
                    return null;
                }));
                if (usable != expected)
                    failures.Add($"{card.Name}: usable={usable} with [{string.Join(", ", board)}]");
            }
        }

        failures.Should().BeEmpty(TapFixtureFormat);
    }

    private static IEnumerable<(string[] Board, bool Expected)> Boards(TapCard card)
    {
        yield return (card.Payable, true);
        if (card.Short is { } unpayable) yield return (unpayable, false);
    }

    private static LiveTable Table(string card, string[] board, ZoneType zone = ZoneType.Battlefield, bool artifactTarget = false,
        bool spellTarget = false) =>
        LiveTable.Create(zone == ZoneType.Graveyard ? new Seat(Battlefield: board, Graveyard: [card])
            : spellTarget ? new Seat(Hand: ["Shock"], Battlefield: [card, "Mountain", .. board])
            : new Seat(Battlefield: [card, .. board]), new Seat(Battlefield: artifactTarget ? ["Grizzly Bears", "Mind Stone"] : ["Grizzly Bears"]));
}
