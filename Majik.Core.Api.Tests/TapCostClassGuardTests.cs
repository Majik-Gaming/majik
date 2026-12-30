using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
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
        bool CreatureDied = false, bool ArtifactTarget = false);

    // CR 602.2b, 601.2h. Read the tap/untap lines independently of the built costs. A matching
    // source can pay once, unless "another" excludes it or the tap symbol already uses it.
    private static IEnumerable<TapCard> PrintedTapCostBoards()
    {
        foreach (var card in Repo.SearchWithRules())
        foreach (var line in (card.OracleText ?? "").Split('\n'))
        {
            var match = Regex.Match(line,
                @"^(?:\{(?<mana>\d+)\}, )?(?<self>\{T\}, )?Tap (?<amount>an|another|two|three|four|five) untapped (?<kind>artifact|white creature|creature|Human|Octopus|Soldier|Spirit|Wizard)s? you control: (?:Tap|Untap|Destroy|Exile) target (?<target>[^.]+)");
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
                ArtifactTarget: match.Groups["target"].Value == "artifact or enchantment");
        }
    }

    private static readonly TapCard[] Activated =
    [
        .. PrintedTapCostBoards(),
        new("Adaptive Gemguard", ["Memnite"], []),
        new("Altar Golem", ["Memnite", "Memnite", "Memnite", "Memnite"], ["Memnite", "Memnite", "Memnite"]),
        new("Ancestor's Prophet", ["Woodland Changeling", "Woodland Changeling", "Woodland Changeling", "Woodland Changeling"], ["Woodland Changeling", "Woodland Changeling", "Woodland Changeling"]),
        new("Captain Janeway, Endgame", ["Wastes", "Wastes"], ["Wastes"]),
        new("Cloudgoat Ranger", ["Woodland Changeling", "Woodland Changeling", "Woodland Changeling"], ["Woodland Changeling", "Woodland Changeling"]),
        new("Collation Trimatrix", ["Memnite", "Memnite"], ["Memnite"]),
        new("Crackling Perimeter", ["Boros Guildgate"], ["Forest"]),
        new("Crookclaw Elder", ["Woodland Changeling"], []),
        new("Deathless Ancient", ["Woodland Changeling", "Woodland Changeling", "Woodland Changeling"],
            ["Woodland Changeling", "Woodland Changeling"], ZoneType.Graveyard),
        new("Cryptbreaker", ["Woodland Changeling", "Woodland Changeling"], ["Woodland Changeling"]),
        new("Drowner of Secrets", [], null),
        new("Hair-Strung Koto", ["Memnite"], []),
        new("Heap Gate", ["Boros Guildgate", "Wastes"], ["Forest", "Wastes"]),
        new("Honor-Worn Shaku", ["Isamaru, Hound of Konda"], []),
        new("Keeper of the Nine Gales", ["Woodland Changeling", "Woodland Changeling"], ["Woodland Changeling"]),
        new("Kumena, Tyrant of Orazca", ["Woodland Changeling"], []),
        new("Larder Zombie", ["Memnite", "Memnite"], ["Memnite"]),
        new("Saradoc, Master of Buckland", ["Woodland Changeling", "Woodland Changeling"], ["Woodland Changeling"]),
        new("Myr Turbine", [.. Enumerable.Repeat("Alpha Myr", 5)], [.. Enumerable.Repeat("Alpha Myr", 4)]),
        new("Network Terminal", ["Memnite", "Wastes"], ["Wastes"]),
        new("Prosperous Partnership", ["Memnite", "Memnite", "Memnite"], ["Memnite", "Memnite"]),
        new("Shadow Stinger", ["Woodland Changeling"], []),
        new("Shao Jun", ["Memnite", "Memnite"], ["Memnite"]),
        new("Shimmer Dragon", ["Ornithopter", "Ornithopter"], ["Ornithopter"]),
        new("Siege Zombie", ["Memnite", "Memnite"], ["Memnite"]),
        new("Skirsdag High Priest", ["Memnite", "Memnite"], ["Memnite"], CreatureDied: true),
        new("Skystrike Officer", ["Woodland Changeling", "Woodland Changeling"], ["Woodland Changeling"]),
        new("Tradewind Rider", ["Memnite", "Memnite"], ["Memnite"]),
        new("Sunshot Militia", ["Memnite"], []),
        new("Azami, Lady of Scrolls", [], null),
        new("Galecaster Colossus", [], null),
        new("Dune Diviner", ["Sunscorched Desert", "Wastes"], ["Wastes"]),
        new("Volrath's Gardens", ["Memnite", "Wastes", "Wastes"], ["Wastes", "Wastes"]),
        new("Black Oak of Odunos", ["Memnite", "Swamp"], ["Swamp"]),
        new("Bramblesnap", [], null),
        new("Dwarven Bloodboiler", [], null),
        new("Gateway Shade", ["Boros Guildgate"], ["Forest"]),
        new("Ghirapur Aether Grid", ["Memnite", "Memnite"], ["Memnite"]),
        new("Goldfury Strider", ["Memnite"], []),
        new("Karplusan Giant", ["Snow-Covered Forest"], ["Forest"]),
        new("Llanowar Behemoth", [], null),
        new("Lodestone Myr", [], null),
        new("Mothdust Changeling", [], null),
        new("Persistent Petitioners", ["Persistent Petitioners", "Persistent Petitioners", "Persistent Petitioners"],
            ["Persistent Petitioners", "Persistent Petitioners"]),
        new("Revelsong Horn", ["Memnite", "Plains"], ["Plains"]),
        new("Root-Kin Ally", ["Memnite"], []),
        new("Scotty, Chief Engineer", ["Memnite"], []),
        new("Spurred Wolverine", ["Spurred Wolverine"], []),
        new("Telethopter", [], null),
        new("Topan Ascetic", [], null),
        new("Tyvar, the Pummeler", ["Memnite"], []),
        new("Warden of the Inner Sky", ["Memnite", "Memnite"], ["Memnite"]),
        new("Whirler Rogue", ["Memnite", "Memnite"], ["Memnite"]),
        new("Selesnya Evangel", ["Memnite", "Wastes"], ["Wastes"]),
        new("Grove of the Guardian", ["Memnite", "Memnite", "Forest", "Plains", "Wastes", "Wastes", "Wastes"],
            ["Memnite", "Forest", "Plains", "Wastes", "Wastes", "Wastes"]),
        new("Voice of the Woods", ["Woodland Changeling", "Woodland Changeling", "Woodland Changeling", "Woodland Changeling"],
            ["Woodland Changeling", "Woodland Changeling", "Woodland Changeling"]),
    ];

    // Mana abilities are listed once per permanent, so these are read off the
    // ability itself.
    private static readonly TapCard[] Mana =
    [
        new("Springleaf Drum", ["Memnite"], []),
        new("Holdout Settlement", ["Memnite"], []),
        new("Survivors' Encampment", ["Memnite"], []),
        new("Heritage Druid", ["Llanowar Elves", "Llanowar Elves"], ["Llanowar Elves"]),
        new("Urza, Lord High Artificer", ["Memnite"], []),
    ];

    // Tap costs paid to cast a spell; proven in their own real-game tests.
    private static readonly HashSet<string> SpellCosts =
    [
        "Battle Screech", "Fear of Exposure", "Gaze of Justice", "Group Project", "Guardian of the Great Door",
        "Shared Discovery", "Warlord's Elite",
    ];

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    public void EveryImplementedCardWithATapCostIsListed()
    {
        var found = CardFilter.Current.Of(Repo.SearchWithRules(), card => card.Name)
            .Where(c => (c.OracleText ?? "").Split('\n').Any(IsTapCostLine))
            .Select(c => c.Name)
            .ToList();

        found.Except(Activated.Concat(Mana).Select(c => c.Name)).Except(SpellCosts).Where(name =>
            NamedCardFactory.DeclaredDefinitionOf(name)?.Faces.Any(face => face.Abilities.Any(ability =>
                ability is TapManaDef { MaterialCost: CostDef.TapPermanents })) != true).Should().BeEmpty(
            "a new card that taps untapped permanents as a cost is added to this guard");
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
                var t = Table(card.Name, board, card.Zone, card.ArtifactTarget);
                var source = (Permanent)t.In(t.Alice, card.Zone, card.Name);
                var ids = source.Abilities.OfType<ActivatedAbility>()
                    .Where(a => a.Costs.OfType<ITapChoiceCost>().Any())
                    .Select(a => a.Id)
                    .ToHashSet();
                if (card.CreatureDied)
                    t.Facade.EventBus.Subscribe<Majik.Core.Events.StepStartedEvent>(step =>
                    {
                        if (step.Player == t.Alice && step.StepType == Majik.Core.StateMachine.StepStateType.PreCombatMain)
                            using (t.Facade.Game.EnterScope())
                                t.Facade.Game.Services.Zones.MoveCard(t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears"),
                                    ZoneType.Battlefield, ZoneType.Graveyard);
                    });
                bool? offered = null;
                await t.RunAsync(InMain(t, p =>
                {
                    offered = p.LegalActions!.ActivatableAbilities.Any(a =>
                        a.PermanentInstanceId == source.InstanceId && ids.Contains(a.AbilityId));
                    return null;
                }));
                if (offered != expected)
                    failures.Add($"{card.Name}: offered={offered} with [{string.Join(", ", board)}]");
            }
        }

        failures.Should().BeEmpty();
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

        failures.Should().BeEmpty();
    }

    private static IEnumerable<(string[] Board, bool Expected)> Boards(TapCard card)
    {
        yield return (card.Payable, true);
        if (card.Short is { } unpayable) yield return (unpayable, false);
    }

    private static LiveTable Table(string card, string[] board, ZoneType zone = ZoneType.Battlefield, bool artifactTarget = false) =>
        LiveTable.Create(zone == ZoneType.Graveyard ? new Seat(Battlefield: board, Graveyard: [card])
            : new Seat(Battlefield: [card, .. board]), new Seat(Battlefield: artifactTarget ? ["Grizzly Bears", "Mind Stone"] : ["Grizzly Bears"]));
}
