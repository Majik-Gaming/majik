using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The per-card games of <see cref="ConditionalSelfStaticFamily"/>: every card with a definition or a factory, whose line
/// the family reads, has the printed change and keywords only while the condition is true for its own controller
/// (CR 109.5, 611.3a). A permanent of the right kind under an opponent's control changes nothing. The scenarios seat the
/// same game with a controller who does not own the card, at three seats, and with a token copy.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(ConditionalSelfStaticFamily.FamilyName)]
public sealed class ConditionalSelfStaticLinesInAGameTests
{
    public static IPlaysLine LineGame => new CardLineGame(async (name, lines) =>
    {
        await Play(name, Variant.Plain);
        // An ability the line quotes does what it says while the condition holds, and is not there without it.
        foreach (var line in lines)
        {
            var parts = ConditionalSelfStaticFamily.Parse(line.Parameters)!;
            if (parts.Quote is not { } quote) continue;
            var entity = EmbeddedCardRepository.Shared.GetByName(name)!;
            if (QuotedAbility.ReadLiveTrigger(quote, entity) is { } live && QuotedConditionalGrantGames.Plays(live))
            {
                await QuotedConditionalGrantGames.PlayCard(name, entity, parts, live);
                continue;
            }
            if (ConditionPhrases.Condition(parts.Condition, entity) is ConditionDef.GraveyardCount graveyard
                && Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(quote, entity, out _) is { } trigger)
            {
                foreach (var seats in new[] { 2, 4 })
                foreach (var enabled in new[] { false, true })
                {
                    using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
                    var card = (Permanent)game.Place(game.Alice, name,
                        trigger.When is TriggerDef.EntersSelf ? ZoneType.Hand : ZoneType.Battlefield);
                    GraveyardCountArrangement.PrepareFalse(game, game.Alice, graveyard);
                    var takeAway = enabled ? GraveyardCountArrangement.Enable(game, game.Alice, graveyard) : () => { };
                    (await GraveyardGrantedTriggerGame.Play(game, game.Alice, card, trigger,
                        trigger.When is TriggerDef.EntersSelf or TriggerDef.BecomesTarget ? takeAway : () => { }, enabled)).Should().BeTrue();
                }
                continue;
            }
            await (name switch
            {
                _ when quote == "When this creature dies, draw a card." => DrawsOnDeath(name, parts.Condition),
                "Tyrant's Familiar" => TheFamiliarsAbility(),
                "Goddric, Cloaked Reveler" => new GoddricInAGameTests().TheAbilityPumpsEveryDragonYouControlAsItResolves(2),
                _ => throw new NotSupportedException($"{name}: no game plays the ability its line quotes: {quote}"),
            });
        }

        // CR 603.10a. Look back at the condition immediately before the creature died.
        static async Task DrawsOnDeath(string name, string condition)
        {
            var filter = ConditionalSelfStaticFamily.ReadCondition(condition, EmbeddedCardRepository.Shared.GetByName(name)!)!.AsFilter();
            foreach (var enabled in new[] { false, true })
            {
                using var game = Table.New(deck: ["Forest", "Forest"]);
                var table = Table.Of(game);
                var card = table.Arrive(name);
                var undo = ConditionArrangement.Satisfy(game, table.You, card, filter);
                if (!enabled) undo();
                var before = table.You.Zones.Hand.Count;
                game.Leave(card, ZoneType.Graveyard);
                await game.ResolveAsync();
                table.You.Zones.Hand.Count.Should().Be(before + (enabled ? 1 : 0), $"{name}: {condition} was {enabled}");
            }
        }

        static async Task TheFamiliarsAbility()
        {
            var games = new DefendingPlayerDamageInAGameTests();
            await games.WithTheCommanderItIsSevenSevenAndDealsSevenToTheDefendersCreature();
            await games.ItAttacksTheTurnItEntersAndHasTheAbilityOnlyWithTheCommander(commanded: false);
            await games.EachTriggerOffersItsOwnDefendingPlayersCreaturesAtFourSeats();
        }
    });

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(ConditionalSelfStaticFamily.FamilyName);

    /// <summary>A card built from its text alone has no static ability of this line, so it is neither played nor claimed.</summary>
    // A hand-written factory keeps its own citation: it installs its own static, not the family's definition.
    public static bool Plays(CardEntity card, PrintedLine line) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryLine_HoldsOnlyWhileItsConditionDoes(string name) => Play(name, Variant.Plain);

    internal static async Task Play(string name, Variant variant)
    {
        foreach (var line in Family.LinesOf(name))
        {
            var parts = ConditionalSelfStaticFamily.Parse(line.Parameters)!;
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            var condition = ConditionalSelfStaticFamily.ReadCondition(parts.Condition, row);
            var filter = condition?.AsFilter() ?? StaticDeclarationGame.SelfCondition(parts.Condition, row);
            string[] mine = ["Isamaru, Hound of Konda"];
            using var game = Table.New(variant, commanders: filter is
                Core.Targeting.ObjectFilter.YouControlOne { Matching: Core.Targeting.ObjectFilter.And { A: Core.Targeting.ObjectFilter.IsCommander } }
                ? [mine, mine, mine, mine, mine] : null);
            var table = Table.Of(game);
            // CR 111.1, 707.2: a token copy can itself satisfy "you control a token". The
            // original shows the unmodified size, and the copy keeps the bonus even on its own.
            var original = variant == Variant.Copy && filter is
                Core.Targeting.ObjectFilter.YouControlOne { Matching: Core.Targeting.ObjectFilter.IsAToken }
                ? table.Stage(name) : null;
            var card = original is null ? table.Arrive(name) : table.TakeNow(original);
            if (condition is ConditionDef.GraveyardCount graveyard)
                GraveyardCountArrangement.PrepareFalse(game, table.You, graveyard);
            var playerFact = StaticPlayerConditionGame.Handles(filter);
            if (playerFact) await StaticPlayerConditionGame.PrepareFalse(game, card.Controller!, filter);
            else StaticSourceConditionGame.PrepareFalse(game, card, filter);
            var before = Read(original ?? card);
            // The object that enables a keyword can also affect another line's count (a Gate or a Treefolk).
            // The separate line's game checks its count; this game still checks every printed keyword.
            var countedSize = NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0].Abilities
                .Any(ability => ability is CountedPowerToughnessDef) == true
                || PrintedLines.Of(row).Any(other => other.Text != line.Text && other.Text.Contains(" for each ", StringComparison.Ordinal));
            var readsSize = parts.Becomes is not null || parts.Change is not null || !countedSize && filter is not Core.Targeting.ObjectFilter.PowerCompared;
            ConditionalSelfStaticProof.CheckCombat(game, card, parts.Combat, enabled: false);
            // An animation sets the base power and toughness; a change adds to the printed ones (CR 613.4b, 613.4c).
            var has = (Power: parts.Becomes?.Power ?? before.Power + (parts.Change?.Power ?? 0),
                Toughness: parts.Becomes?.Toughness ?? before.Toughness + (parts.Change?.Toughness ?? 0),
                Keywords: before.Keywords.Union(parts.Keywords.Select(k => k.ToLowerInvariant())).Order(StringComparer.Ordinal).ToArray());

            if (condition is ConditionDef.SourceEnteredThisTurn)
            {
                if (variant != Variant.Copy)
                {
                    var controller = card.Controller!;
                    game.Leave(card, ZoneType.Hand);
                    game.MoveOntoBattlefield(controller, card);
                }
                card.HasEffectiveKeyword(parts.Keywords.Single()).Should().BeTrue();
                await game.RunTurnAsync(table.You);
                card.HasEffectiveKeyword(parts.Keywords.Single()).Should().BeFalse();
                continue;
            }

            // CR 611.3a: before the condition is true the line gives nothing, or an effect that always holds would pass.
            before.Keywords.Intersect(parts.Keywords.Select(k => k.ToLowerInvariant())).Should().BeEmpty($"{name}: {parts.Condition} is false");
            var alone = original is null ? before : has;
            if (original is not null) Expect(card, has, readsSize, $"{name}: the copy is itself a token");

            // "It's enchanted" asks the creature, whoever controls the Aura; the others ask for your permanents.
            if (filter is Core.Targeting.ObjectFilter.YouControlOne or Core.Targeting.ObjectFilter.YouControlSeveral
                or Core.Targeting.ObjectFilter.NonlandEntriesForYou)
            {
                ConditionArrangement.Satisfy(game, table.Foe, card, filter);
                Expect(card, alone, readsSize, $"{name}: an opponent's permanents do not count");
            }
            var controllerNow = card.Controller!;
            var castsBefore = game.Services.TurnState.NoncreatureSpellsCastByPlayer(controllerNow);
            var prowess = card.Abilities.OfType<TriggeredAbility>().Count(ability => ability.KeywordName == "Prowess");
            var undo = playerFact ? await StaticPlayerConditionGame.Enable(game, controllerNow, card, filter) : null;
            var undoOther = playerFact ? null : parts.Combat.Length > 0
                ? StaticDeclarationGame.EnableSelf(game, table.You, card, filter)
                : ConditionArrangement.Satisfy(game, table.You, card, filter);
            // The real casts also resolve the card's printed prowess abilities (CR 702.108a).
            var prowessBonus = playerFact ? prowess * Math.Max(0, game.Services.TurnState.NoncreatureSpellsCastByPlayer(controllerNow) - castsBefore) : 0;
            Expect(card, (has.Power + prowessBonus, has.Toughness + prowessBonus, has.Keywords), readsSize, $"{name}: {parts.Condition} is true");
            ConditionalSelfStaticProof.CheckCombat(game, card, parts.Combat, enabled: true);
            if (undo is not null) await undo();
            else undoOther!();
            Expect(card, alone, readsSize, $"{name}: the added permanent is gone");
            ConditionalSelfStaticProof.CheckCombat(game, card, parts.Combat, enabled: false);
            game.Leave(card, ZoneType.Graveyard);
        }
    }

    private static (int Power, int Toughness, string[] Keywords) Read(Permanent card)
    {
        var (power, toughness) = ConditionalSelfStaticProof.StatsAsideFromCounters(card);
        return (power, toughness, [.. StaticBonusProof.Keywords(card)]);
    }

    private static void Expect(Permanent card, (int Power, int Toughness, string[] Keywords) expected, bool readsSize, string because)
    {
        var (power, toughness, keywords) = Read(card);
        if (readsSize) (power, toughness).Should().Be((expected.Power, expected.Toughness), because);
        keywords.Should().Equal(expected.Keywords, because);
    }
}
