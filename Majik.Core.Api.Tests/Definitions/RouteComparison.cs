using System.Text;
using System.Text.RegularExpressions;
using Majik.Bot;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Game.Offering;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
using Majik.Core.StateMachine;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// The same scripted games played twice, the card built once as the pool builds it and once from another definition
/// (<c>replace-factories</c>: the two routes, before the factory goes). They are played at two and at four seats, and
/// with every optional question answered yes and then no. After every step it keeps life, mana, every zone, what each
/// permanent carries, its colours, power, toughness, types and keywords, the targets and library cards offered, how
/// often a player was asked, what may be activated, and the events by kind. Object ids and the order of abilities are
/// left out. An ability no game used is named: two builds that both did nothing are not shown to be alike.
/// </summary>
internal static partial class RouteComparison
{
    /// <summary>One step of one game.</summary>
    internal sealed record Step(string Name, string State);

    /// <summary>What the games of one card showed.</summary>
    /// <param name="Differences">Each step whose state differs, with the lines of both states.</param>
    /// <param name="NotPlayed">Each ability that no game used, and a card no game could cast: the comparison says
    /// nothing about it, and it is read by eye.</param>
    internal sealed record Result(IReadOnlyList<string> Differences, IReadOnlyList<string> NotPlayed);

    /// <summary>The steps of one build, and which of its abilities did something.</summary>
    internal sealed record Games(IReadOnlyList<Step> Steps, IReadOnlyList<string> NotPlayed);

    private static readonly string[] Board =
        ["Grizzly Bears", "Ornithopter", "Glorious Anthem", "Plains", "Island", "Swamp", "Mountain", "Forest"];

    private static readonly string[] Library =
        ["Plains", "Island", "Swamp", "Mountain", "Forest", "Grizzly Bears", "Ornithopter", "Lightning Bolt", "Forest", "Plains",
         "Stomping Ground", "Island", "Swamp", "Mountain", "Grizzly Bears", "Lightning Bolt"];

    /// <summary>Where a land that enters is asked about the board: the lands of its controller and of each opponent
    /// (the rest of <see cref="Board"/> stays), and its controller's life.</summary>
    private sealed record EntryBoard(string Name, IReadOnlyList<string> Mine, IReadOnlyList<string> Theirs, int Life = 20);

    private static readonly string[] Basics = ["Plains", "Island", "Swamp", "Mountain", "Forest"];

    // CR 614.1c — a land's entry condition reads the board, so each answer it can give needs a board that asks for it:
    // none, one, two and three lands, each basic type on its own, two lands with no basic type, every basic type on
    // nonbasic lands alone (CR 205.4c: "a Plains" is not "a basic Plains"), lands the opponents alone hold, and a
    // controller who can or can barely pay life. The full board above holds five.
    private static readonly EntryBoard[] EntryBoards =
    [
        new("no lands", [], []),
        .. Basics.Select(basic => new EntryBoard($"one {basic}", [basic], [])),
        new("two lands", ["Plains", "Island"], ["Plains", "Island"]),
        new("two lands with no basic type", ["Wastes", "Mutavault"], Basics),
        new("three nonbasic lands with every basic type", ["Temple Garden", "Steam Vents", "Blood Crypt"], []),
        new("only its opponents have lands", [], Basics),
        new("at 2 life", Basics, Basics, Life: 2),
        new("at 1 life", Basics, Basics, Life: 1),
    ];

    private const string Pool = "{W}{W}{W}{W}{U}{U}{U}{U}{B}{B}{B}{B}{R}{R}{R}{R}{G}{G}{G}{G}{C}{C}{C}{C}";

    [GeneratedRegex("#[0-9a-f]{6}")]
    private static partial Regex Id();

    [GeneratedRegex(@"ManaUnit \{[^}]*\{[^}]*\}[^}]*Color = (?<color>\w+)[^}]*\}")]
    private static partial Regex Unit();

    /// <summary>Plays both builds and compares them step by step.</summary>
    public static async Task<Result> CompareAsync(string card, CardDefinition? before, CardDefinition after)
    {
        var prepareCopyTarget = after.Faces.Any(face =>
            face.Spell?.Effect is EffectDef.CopySpell { Subject: SpellCopySubject.Target });
        var prepareCounterTarget = after.Faces.Any(face => CountersStackObject(face.Spell?.Effect));
        var aimAtSource = after.Faces.SelectMany(face => face.Abilities).OfType<TriggeredAbilityDef>()
            .Any(ability => ability.When is TriggerDef.SpellCast
                { TargetsAtCast: TriggerDef.SpellCast.AnnouncedTargetTest.Matching { Source: not null } }
                or TriggerDef.BecomesTarget { PrintedReference: not null, Who: TriggerPlayer.APlayer });
        var endStepWithoutArtifacts = after.Faces.SelectMany(face => face.Abilities).OfType<TriggeredAbilityDef>()
            .Any(ability => ability is { When: TriggerDef.EachPlayerStep { Step: StepStateType.End },
                Effect: EffectDef.SacrificeSource, If: ConditionDef.YouControlNone
                    { Filter: ObjectFilter.HasCardType { Type: CardType.Artifact } } });
        var graveyardPayments = Seq.Of<CostDef>(after.Faces.SelectMany(face => face.Abilities).OfType<ActivatedAbilityDef>()
            .Where(ability => ability.ActivatedFrom == ZoneType.Graveyard).SelectMany(ability => ability.Costs)
            .Where(cost => cost is CostDef.Sacrifice).Distinct().ToArray());
        var compareBlocking = after.Faces.Any(face => face.Abilities.Any(ability => ability is RuleEffects.BlockPermission));
        var compareGrantedAnimation = after.Faces.SelectMany(face => face.Abilities).OfType<ActivatedAbilityDef>()
            .Any(ability => ability.Effect is EffectDef.AnimateSelf { Grants: not null });
        var needsUnpaidCast = after.Faces.SelectMany(face => face.Abilities).OfType<TriggeredAbilityDef>()
            .Any(ability => ability.If is ConditionDef.NoManaSpentOnTriggeringSpell);
        var needsCombatDamage = after.Faces.SelectMany(face => face.Abilities).OfType<ActivatedAbilityDef>()
            .Any(ability => ability.Targets.Any(target => target.Filter is CombatDamagedPlayerSelector));
        var creatureCombat = after.Faces.SelectMany(face => face.Abilities).OfType<TriggeredAbilityDef>()
            .Select(ability => ability.When).FirstOrDefault(when => when is TriggerDef.BlocksCreatureSelf or TriggerDef.HitsCreatureSelf
                or TriggerDef.BlockChange { Kind: TriggerDef.BlockEventKind.BecomesBlocked, PrintedReference: not null });
        var events = after.Faces.SelectMany(face => face.Abilities).OfType<TriggeredAbilityDef>()
            .Select(ability => ability.When).ToArray();
        var castWithSelfPayment = after.Faces.SelectMany(face => face.Abilities).OfType<TriggeredAbilityDef>()
            .FirstOrDefault(ability => ability.When is TriggerDef.SpellCast
                && ability.Effect is EffectDef.MayPay { Price: CostDef.SacrificeSelf })?.When as TriggerDef.SpellCast;
        var discards = events.Any(trigger => trigger is TriggerDef.PlayerDiscards);
        var opponentGains = events.Any(trigger => trigger is TriggerDef.LifeGain { Who: TriggerPlayer.AnOpponent });
        var attachedGains = after.Faces.SelectMany(face => face.Abilities).OfType<AbilityDef.Static>()
            .Any(ability => ability.Effect.Affects.Equals(Selector.AttachedTo)
                && ability.Effect.Parts.OfType<LayerPart.Abilities>().Any(layer => layer.Change is AbilityChange.AddAbilities add
                    && add.Added.OfType<TriggeredAbilityDef>().Any(trigger => trigger.When is TriggerDef.LifeGain)));

        var first = await PlayAsync(card, before, prepareCopyTarget: prepareCopyTarget, aimAtSource: aimAtSource,
            prepareCounterTarget: prepareCounterTarget, graveyardPayments: graveyardPayments, compareBlocking: compareBlocking,
            needsUnpaidCast: needsUnpaidCast, needsCombatDamage: needsCombatDamage, creatureCombat: creatureCombat,
            discards: discards, opponentGains: opponentGains, attachedGains: attachedGains, castWithSelfPayment: castWithSelfPayment,
            endStepWithoutArtifacts: endStepWithoutArtifacts, compareGrantedAnimation: compareGrantedAnimation);
        var second = await PlayAsync(card, after, prepareCopyTarget: prepareCopyTarget, aimAtSource: aimAtSource,
            prepareCounterTarget: prepareCounterTarget, graveyardPayments: graveyardPayments, compareBlocking: compareBlocking,
            needsUnpaidCast: needsUnpaidCast, needsCombatDamage: needsCombatDamage, creatureCombat: creatureCombat,
            discards: discards, opponentGains: opponentGains, attachedGains: attachedGains, castWithSelfPayment: castWithSelfPayment,
            endStepWithoutArtifacts: endStepWithoutArtifacts, compareGrantedAnimation: compareGrantedAnimation);
        var differences = new List<string>();
        foreach (var name in first.Steps.Select(s => s.Name).Union(second.Steps.Select(s => s.Name)))
        {
            // The order of a card's abilities is not compared: the steps of one kind are matched by their state.
            var one = first.Steps.Where(s => s.Name == name).Select(s => s.State).Order(StringComparer.Ordinal).ToList();
            var two = second.Steps.Where(s => s.Name == name).Select(s => s.State).Order(StringComparer.Ordinal).ToList();
            if (!one.SequenceEqual(two))
                differences.Add($"{card}: {name}\n{Lines(one.Except(two), two.Except(one), "as built")}\n{Lines(two.Except(one), one.Except(two), "definition")}");
        }
        return new(differences, [.. first.NotPlayed.Select(n => $"as built: {n}").Concat(second.NotPlayed.Select(n => $"definition: {n}"))]);
    }

    private static bool CountersStackObject(EffectDef? effect) => effect switch
    {
        EffectDef.CounterSpell => true,
        EffectDef.MayPay payment => CountersStackObject(payment.Then) || CountersStackObject(payment.Otherwise),
        EffectDef.Modal modal => modal.Modes.Any(mode => CountersStackObject(mode.Effect)),
        EffectDef.Sequence sequence => sequence.Steps.Any(CountersStackObject),
        _ => false,
    };

    // The lines of these states that the other side's states do not have.
    private static string Lines(IEnumerable<string> states, IEnumerable<string> others, string side)
    {
        var there = others.SelectMany(s => s.Split('\n')).ToHashSet(StringComparer.Ordinal);
        return string.Join('\n', states.SelectMany(s => s.Split('\n')).Where(l => !there.Contains(l)).Distinct()
            .Select(l => $"  {side}: {l}"));
    }

    internal static async Task<Games> PlayAsync(string card, CardDefinition? definition, IReadOnlyList<string>? library = null,
        Func<TestGame, Action>? watch = null, bool prepareCopyTarget = false, bool aimAtSource = false,
        bool prepareCounterTarget = false, Seq<CostDef> graveyardPayments = default, bool compareBlocking = false,
        bool needsUnpaidCast = false, bool needsCombatDamage = false, TriggerDef? creatureCombat = null,
        bool discards = false, bool opponentGains = false, bool attachedGains = false,
        TriggerDef.SpellCast? castWithSelfPayment = null, bool endStepWithoutArtifacts = false,
        bool compareGrantedAnimation = false)
    {
        var steps = new List<Step>();
        var definitions = definition is null ? null : new Dictionary<string, CardDefinition> { [card] = definition };
        var row = EmbeddedCardRepository.Shared.GetByName(card)!;
        var materialPrices = Majik.Core.CardText.PrintedLines.Of(row).Select(line =>
                Majik.Core.CardText.Families.FixedManaActivation.Read(line.Text, row)?.MaterialCost)
            // A price in life or energy has nothing to arrange on the board.
            .Where(cost => cost is CostDef.Sacrifice or CostDef.TapPermanents).OfType<CostDef>().Distinct().ToArray();
        var spell = row.TypeLine.Contains("Instant", StringComparison.Ordinal) || row.TypeLine.Contains("Sorcery", StringComparison.Ordinal);

        // What each ability is, by its place on the card, and which of them some game used.
        List<string> activated, triggered;
        bool kickedEntry;
        using (var probe = Table.Set(card, definitions, ZoneType.Battlefield, seats: 2, yes: true, library ?? Library))
        {
            activated = [.. Activatable(probe.Subject).Select(Words)];
            triggered = [.. probe.Subject.Abilities.OfType<ITriggeredAbility>().Select(Words)];
            kickedEntry = !spell && triggered.Count != 0 && PrintedCastCosts.Kicker(probe.Subject) is not null;
        }
        var used = new HashSet<string>(StringComparer.Ordinal);
        var problems = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var (seats, yes) in new[] { (2, true), (2, false), (4, true), (4, false) })
        {
            var where = $" ({seats} seats, {(yes ? "yes" : "no")})";
            await Game("cast", ZoneType.Hand, async (table, subject) =>
                Used("cast", subject is Land
                    ? await table.Game.ActAsync(table.Game.Alice, new PriorityAction.PlayLand(subject))
                    : await table.Game.CastAsync(table.Game.Alice, subject)));
            if (kickedEntry)
                await Game("cast with kicker", ZoneType.Hand, (table, subject) =>
                    table.Game.ActAsync(table.Game.Alice,
                        new PriorityAction.CastSpell(subject, [], AdditionalCosts: [PrintedCastCosts.Kicker(subject)!])));
            if (compareBlocking)
                await Game("blocking capacity with counters and attachments", ZoneType.Battlefield, (table, subject) =>
                {
                    using var scope = table.Game.Game.EnterScope();
                    var host = (Permanent)table.Game.Alice.Zones.Battlefield.GetCards().First(card => card.Name == "Grizzly Bears");
                    host.Counters.Add(CounterType.PlusOnePlusOne, 1);
                    var source = (Permanent)subject;
                    if (source.Subtypes.Contains(CardSubtype.Equipment) || source.Subtypes.Contains(CardSubtype.Aura))
                        source.AttachTo(host);
                    else if (source.IsEffectivelyCreature())
                        for (var i = 0; i < 2; i++)
                            ((Permanent)table.Game.Place(table.Game.Alice, "Bonesplitter")).AttachTo(source);
                    return Task.FromResult(true);
                });
            if (spell)
            {
                if (SplitCards.Named(card) is { Fuse: true } split)
                {
                    foreach (var fused in new[] { false, true })
                    {
                        var way = fused ? "cast both halves" : "cast the right half";
                        await Game(way, ZoneType.Hand, async (table, subject) =>
                        {
                            var action = new PriorityAction.CastSpell(subject, [],
                                AlternativeCost: new SplitCardCastCost(split, fused));
                            var done = await table.Game.ActAsync(table.Game.Alice, action);
                            if (!done) problems.TryAdd(way, $"{way} did not play{where}");
                            return done;
                        });
                    }
                }
                foreach (var (happens, act) in SpellGames)
                    await Game(happens, ZoneType.Hand, act);
                // CR 702.34a — the ways the game offers to cast it from the graveyard (flashback).
                await Game("cast from the graveyard", ZoneType.Graveyard, async (table, subject) =>
                {
                    var offer = CastOptions.Candidates(table.Game.Alice, table.Game.Context(table.Game.Alice))
                        .FirstOrDefault(o => ReferenceEquals(o.Card, subject));
                    return offer is not null && await table.Game.ActAsync(table.Game.Alice,
                        new PriorityAction.CastSpell(subject, [], AlternativeCost: offer.Alternative));
                });
            }
            else
            {
                await Game("enters", ZoneType.Hand, (table, subject) =>
                {
                    table.Game.MoveOntoBattlefield(table.Game.Alice, subject);
                    return Task.FromResult(true);
                });
                await Game("dies", ZoneType.Battlefield, (table, subject) =>
                {
                    table.Game.Leave(subject, ZoneType.Graveyard);
                    return Task.FromResult(true);
                });
                if (row.Layout == "leveler" && DefinitionGenerator.GenerateReplacing(row).Card is { } leveler)
                {
                    var levels = leveler.Definition.Faces[0].Abilities.OfType<LevelBandActivation>()
                        .SelectMany(symbol => new[] { symbol.Band.MinLevel - 1, symbol.Band.MinLevel,
                            symbol.Band.MaxLevel == int.MaxValue ? symbol.Band.MinLevel + 1 : symbol.Band.MaxLevel })
                        .Where(level => level >= 0).Distinct();
                    foreach (var level in levels)
                        await Game($"level {level}", ZoneType.Battlefield, (table, subject) =>
                        {
                            if (level > 0) ((Permanent)subject).Counters.Add(CounterType.Level, level);
                            return Task.FromResult(true);
                        });
                }
                await Game("its controller's turn", ZoneType.Battlefield, (table, _) => TurnAsync(table, table.Game.Alice));
                await Game("an opponent's turn", ZoneType.Battlefield, (table, _) => TurnAsync(table, table.Game.Bob));
                if (endStepWithoutArtifacts)
                    await Game("an opponent's end step with no artifacts", ZoneType.Battlefield, async (table, _) =>
                    {
                        var game = table.Game;
                        foreach (var artifact in game.Alice.Zones.Battlefield.CardsView
                                     .Where(card => card.HasType(CardType.Artifact)).ToArray())
                            game.Leave(artifact, ZoneType.Graveyard);
                        game.SetTurn(game.Bob);
                        await game.BeginStepAsync(StepStateType.End);
                        return true;
                    });
                foreach (var (happens, act) in Happenings)
                    await Game(happens, ZoneType.Battlefield, async (table, _) => { await act(table.Game); return true; });
                if (castWithSelfPayment is not null)
                    await Game("qualifying cast for a self-sacrifice", ZoneType.Battlefield, async (table, _) =>
                    {
                        var game = table.Game;
                        var you = game.Alice;
                        var (matching, _) = CastSpells.Of($"Whenever {SpellCastTriggerFamily.WordsOf(castWithSelfPayment)}");
                        await CastSpells.Cast(game, you, CastSpells.Hold(game, you, matching!));
                        return true;
                    });
                if (discards)
                    await Game("its controller discards together", ZoneType.Battlefield, (table, _) =>
                    {
                        Families.PlayerDiscardsEventGame.Discard(table.Game, table.Game.Alice, 2);
                        return Task.FromResult(true);
                    });
                if (opponentGains)
                    await Game("an opponent gains life", ZoneType.Battlefield, (table, _) =>
                    {
                        Families.LifeGainEventGame.Gain(table.Game, table.Game.Bob, 3);
                        return Task.FromResult(true);
                    });
                if (attachedGains)
                {
                    await Game("cast its Aura", ZoneType.Hand, async (table, subject) =>
                    {
                        var game = table.Game;
                        var host = (Permanent)game.Bob.Zones.Battlefield.CardsView.First(card => card.Name == "Grizzly Bears");
                        return Used("cast", await game.CastAsync(game.Alice, subject, host));
                    });
                    await Game("two gains by the enchanted creature's controller", ZoneType.Battlefield, (table, subject) =>
                    {
                        var game = table.Game;
                        var host = (Permanent)game.Bob.Zones.Battlefield.CardsView.First(card => card.Name == "Grizzly Bears");
                        using (game.Game.EnterScope()) ((Permanent)subject).AttachTo(host);
                        Families.LifeGainEventGame.Gain(game, game.Bob, 3);
                        Families.LifeGainEventGame.Gain(game, game.Bob, 2);
                        game.Leave(subject, ZoneType.Exile);
                        return Task.FromResult(true);
                    });
                }
                if (needsUnpaidCast)
                    await Game("an opponent casts a spell without spending mana", ZoneType.Battlefield, async (table, _) =>
                    {
                        table.Game.SetTurn(table.Game.Bob);
                        await Casts(table.Game, table.Game.Bob, "Ornithopter");
                        return true;
                    });
                if (row.OracleText?.Contains("second spell each turn", StringComparison.Ordinal) == true)
                    await Game("an opponent casts their second spell", ZoneType.Battlefield, async (table, _) =>
                    {
                        var game = table.Game;
                        game.SetTurn(game.Bob);
                        await Casts(game, game.Bob, "Opt");
                        await game.ResolveAsync();
                        await Casts(game, game.Bob, "Lightning Bolt", game.Alice);
                        return true;
                    });
                if (aimAtSource)
                    await Game("its controller casts a spell targeting it", ZoneType.Battlefield, async (table, subject) =>
                    {
                        await Casts(table.Game, table.Game.Alice, "Giant Growth", subject);
                        return true;
                    });
            }

            if (row.TypeLine.Contains("Land", StringComparison.Ordinal))
                foreach (var board in EntryBoards)
                {
                    await Game($"played, {board.Name}", ZoneType.Hand, async (table, subject) =>
                        await table.Game.ActAsync(table.Game.Alice, new PriorityAction.PlayLand(subject)), board);
                    await Game($"put onto the battlefield, {board.Name}", ZoneType.Hand, (table, subject) =>
                    {
                        table.Game.MoveOntoBattlefield(table.Game.Alice, subject);
                        return Task.FromResult(true);
                    }, board);
                }

            if (creatureCombat is not null)
                await Game("blocks or damages a creature", ZoneType.Battlefield,
                    (table, subject) => FightInCombat(table, (Permanent)subject, creatureCombat));

            // One game for each thing that may be activated: a cost may remove the card.
            for (var i = 0; i < activated.Count; i++)
            {
                var index = i;
                foreach (var zone in new[] { ZoneType.Battlefield, ZoneType.Hand, ZoneType.Graveyard })
                {
                    if (spell && zone == ZoneType.Battlefield) continue;
                    await Game($"activate from the {zone}", zone, async (table, subject) =>
                    {
                        if (zone == ZoneType.Graveyard && graveyardPayments.Count > 0)
                            RequiredCastPaymentFixture.Supply(table.Game, table.Game.Alice, graveyardPayments);
                        return Used($"activated {index}", await Activate(table.Game, table.Game.Alice, subject, index));
                    });
                }
                if (spell) continue;
                if (needsCombatDamage)
                    await Game("activate after dealing combat damage", ZoneType.Battlefield, async (table, subject) =>
                    {
                        var game = table.Game;
                        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration((Permanent)subject, game.Bob)]));
                        await game.RunTurnAsync(game.Alice, 1);
                        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
                        return Used($"activated {index}", await Activate(game, game.Alice, subject, index));
                    });
                if (compareGrantedAnimation)
                    await Game("activate, then use the granted ability", ZoneType.Battlefield, async (table, subject) =>
                    {
                        var game = table.Game;
                        var before = Activatable(subject);
                        if (!await Activate(game, game.Alice, subject, index)) return false;
                        await game.ResolveAsync();
                        var granted = subject.Abilities.OfType<IActivatedAbility>()
                            .FirstOrDefault(ability => !before.Contains(ability));
                        return granted is not null && await game.ActivateAsync(game.Alice, granted);
                    });
                // The effect lasts as long as it says, and what it gave is used in combat.
                await Game("activate, then the turn", ZoneType.Battlefield, async (table, subject) =>
                {
                    if (!await Activate(table.Game, table.Game.Alice, subject, index)) return false;
                    await table.Game.ResolveAsync();
                    return await TurnAsync(table, table.Game.Alice);
                });
                // CR 109.5, 602.2 — "you" is the player who controls the ability, whoever owns the card.
                await Game("activate after a change of control", ZoneType.Battlefield, (table, subject) => Taken(table, subject, index));
                // CR 113.7a, 608.2h — the ability exists independently of its source.
                await Game("activate after a change of control, then the source leaves", ZoneType.Battlefield, async (table, subject) =>
                {
                    if (!await Taken(table, subject, index)) return false;
                    if (subject.Zone == ZoneType.Battlefield) table.Game.Leave(subject, ZoneType.Graveyard);
                    return true;
                });
            }

            async Task Game(string name, ZoneType zone, Func<Table, Card, Task<bool>> act, EntryBoard? board = null)
            {
                using var table = Table.Set(card, definitions, zone, seats, yes, library ?? Library, board);
                if (zone == ZoneType.Battlefield)
                    foreach (var price in materialPrices)
                    {
                        Families.MaterialForManaLinesInAGameTests.Arrange(table.Game, table.Game.Alice, price);
                        Families.MaterialForManaLinesInAGameTests.Arrange(table.Game, table.Game.Bob, price);
                    }
                // What a guard checks once the game is over.
                var check = watch?.Invoke(table.Game);
                string outcome;
                try
                {
                    if (prepareCopyTarget && zone == ZoneType.Hand)
                    {
                        await Casts(table.Game, table.Game.Bob, "Lightning Bolt", table.Game.Alice);
                        await Casts(table.Game, table.Game.Bob, "Opt");
                    }
                    if (prepareCounterTarget && zone == ZoneType.Hand && name != "a bot's turn")
                        Families.CounterSpellGame.Offer(table.Game, table.Game.Alice, table.Game.Bob, row.OracleText);
                    var done = await act(table, table.Subject);
                    await table.Game.ResolveAsync();
                    outcome = done ? "done" : "refused";
                }
                catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException)
                {
                    // Two builds that stop at the same place are not shown to be alike.
                    outcome = $"stopped: {e.GetType().Name}";
                    problems.TryAdd(name, $"{name} stopped: {e.Message}");
                }
                foreach (var ability in table.Triggered) used.Add($"triggered {ability}");
                check?.Invoke();
                steps.Add(new(name + where, $"{outcome}\n{table.Snapshot(compareBlocking)}"));
            }
        }

        var unused = new List<string>(problems.Values);
        if (!used.Contains("cast")) unused.Add("it was never cast or played");
        unused.AddRange(activated.Where((_, i) => !used.Contains($"activated {i}")).Select(a => $"never activated: {a}"));
        unused.AddRange(triggered.Where((_, i) => !used.Contains($"triggered {i}")).Select(t => $"never triggered: {t}"));
        return new(steps, unused);

        bool Used(string what, bool done)
        {
            if (done) used.Add(what);
            return done;
        }
    }

    private static async Task<bool> FightInCombat(Table table, Permanent source, TriggerDef trigger)
    {
        var game = table.Game;
        // A 1/4 survives a 2/3 animated land. Drive the animation with snow mana inside the turn.
        var other = (Permanent)game.Place(game.Bob, "Horned Turtle");
        other.ClearSummoningSickness();
        var attacking = trigger is TriggerDef.HitsCreatureSelf or TriggerDef.BlockChange;
        var (attacker, blocker) = attacking ? (source, other) : (other, source);
        var (offense, defense) = attacking ? (game.Alice, game.Bob) : (game.Bob, game.Alice);
        if (attacking && !source.IsEffectivelyCreature())
        {
            var snow = game.Place(offense, "Snow-Covered Island");
            var island = game.Place(offense, "Island");
            game.Script(offense).QueueManaFrom(snow, island);
            var animation = source.Abilities.OfType<IActivatedAbility>().Single(ability => ability is not IManaAbility);
            game.Script(offense).QueuePriority(new PriorityAction.ActivateAbility(animation, []));
        }
        game.Script(offense).QueueAttackers(new CombatPlan([new(attacker, defense)]));
        game.Script(defense).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        await game.RunTurnAsync(offense, 1);
        await game.RunTurnAsync(game.Bob, game.Players.Count + 2);
        return table.Triggered.Count > 0;
    }

    // What else happens to an instant or sorcery, one game each.
    private static readonly (string Name, Func<Table, Card, Task<bool>> Act)[] SpellGames =
    [
        // A bot answers every question of the cast: targets, X, modes and mana.
        ("a bot casts", (table, subject) =>
        {
            Bot(table.Game);
            return table.Game.CastAsync(table.Game.Alice, subject);
        }),
        // A bot decides for itself what to cast in its turn.
        ("a bot's turn", async (table, _) =>
        {
            Bot(table.Game);
            await table.Game.RunTurnAsync(table.Game.Alice);
            return true;
        }),
        // CR 701.6a.
        ("countered", async (table, subject) =>
        {
            var game = table.Game;
            if (!await game.CastAsync(game.Alice, subject)) return false;
            await Casts(game, game.Bob, "Counterspell", game.Services.Stack.Top!);
            return true;
        }),
        // CR 707.10.
        ("copied", async (table, subject) =>
        {
            var game = table.Game;
            if (!await game.CastAsync(game.Alice, subject)) return false;
            await Casts(game, game.Alice, "Reverberate", game.Services.Stack.Top!);
            return true;
        }),
        // CR 608.2b — every object it targets has gone before it resolves.
        ("its targets gone", async (table, subject) =>
        {
            var game = table.Game;
            if (!await game.CastAsync(game.Alice, subject)) return false;
            if (game.Services.Stack.Top is Majik.Core.Spells.Spell onStack)
                foreach (var target in (onStack.AnnouncedTargets?.SelectMany(slot => slot) ?? onStack.ChosenTargets).ToList())
                {
                    if (target is Majik.Core.Spells.ISpell stackTarget)
                    {
                        await Casts(game, game.Bob, "Counterspell", stackTarget);
                        continue;
                    }
                    if (target is not ICard card) continue;
                    if (card.Zone == ZoneType.Battlefield) game.Leave(card, ZoneType.Exile);
                    // A card targeted in a graveyard leaves from there.
                    else
                        using (game.Game.EnterScope())
                            game.Services.Zones.MoveCard(card, card.Zone, ZoneType.Exile, (Player)card.Owner!);
                }
            return true;
        }),
    ];

    // Both seats of the first two players are bots, the same ones in both games.
    private static void Bot(TestGame game)
    {
        foreach (var player in new[] { game.Alice, game.Bob })
            game.SetAgent(player, new BotPlayerAgent(player, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false)));
    }

    // What other cards and players do while the card is on the battlefield, one game each.
    private static readonly (string Name, Func<TestGame, Task> Act)[] Happenings =
    [
        ("a creature of its controller enters", game => game.EnterAsync(game.Alice, "Grizzly Bears")),
        ("a creature of an opponent enters", game => game.EnterAsync(game.Bob, "Grizzly Bears")),
        ("an artifact enters", game => game.EnterAsync(game.Alice, "Ornithopter")),
        ("a land enters", game => game.EnterAsync(game.Alice, "Forest")),
        ("a creature of its controller dies", game => Leaves(game, game.Alice)),
        ("a creature of an opponent dies", game => Leaves(game, game.Bob)),
        ("its controller casts a creature spell", game => Casts(game, game.Alice, "Grizzly Bears")),
        ("its controller casts an instant", game => Casts(game, game.Alice, "Lightning Bolt", game.Bob)),
        ("an opponent casts an instant", async game =>
        {
            game.SetTurn(game.Bob);
            await Casts(game, game.Bob, "Lightning Bolt", game.Alice);
        }),
        ("its controller gains life", game => Casts(game, game.Alice, "Angel's Mercy")),
        ("its controller draws", game => Casts(game, game.Alice, "Divination")),
    ];

    private static Task Leaves(TestGame game, Player player)
    {
        game.Leave(player.Zones.Battlefield.GetCards().First(c => c.Name == "Grizzly Bears"), ZoneType.Graveyard);
        return Task.CompletedTask;
    }

    private static async Task Casts(TestGame game, Player player, string spell, params object[] targets)
    {
        if (!await game.CastAsync(player, game.Place(player, spell, ZoneType.Hand), targets))
            throw new InvalidOperationException($"{spell} was not cast.");
    }

    // A whole turn in which everything that can attack does, and one creature of the defending player blocks.
    private static async Task<bool> TurnAsync(Table table, Player active)
    {
        var game = table.Game;
        var defender = active == game.Alice ? game.Bob : game.Alice;
        game.Script(active).QueueAttackers(eligible => new([.. eligible.Select(a => new AttackerDeclaration(a, defender))]));
        await game.RunTurnAsync(active);
        return true;
    }

    private static async Task<bool> Taken(Table table, Card subject, int index)
    {
        if (subject is not Permanent permanent) return false;
        permanent.ChangeController(table.Game.Bob);
        permanent.ClearSummoningSickness();
        table.Game.SetTurn(table.Game.Bob);
        return await Activate(table.Game, table.Game.Bob, subject, index);
    }

    // Enough of an ability to find it on the card.
    private static string Words(IAbility ability) => ability switch
    {
        IManaAbility mana => $"mana {mana.ManaGenerated}",
        LoyaltyAbility loyalty => $"loyalty {loyalty.LoyaltyChange}",
        ActivatedAbility activated => string.Join(", ", activated.Costs.Select(c => c.Description)) + ": "
            + string.Join(" ", activated.Effects.Select(e => e.GetType().Name)),
        _ => ability.GetType().Name + " " + ability,
    };

    private static List<IAbility> Activatable(Card card) =>
        [.. card.Abilities.Where(a => a is IActivatedAbility or IManaAbility or LoyaltyAbility)];

    private static async Task<bool> Activate(TestGame game, Player player, Card card, int index) =>
        Activatable(card)[index] switch
        {
            IManaAbility mana => await game.ActAsync(player, new PriorityAction.ActivateManaAbility(card, mana)),
            IActivatedAbility ability => await game.ActivateAsync(player, ability),
            LoyaltyAbility ability => await ActivateLoyalty(game, player, ability),
            _ => false,
        };

    private static Task<bool> ActivateLoyalty(TestGame game, Player player, LoyaltyAbility ability)
    {
        // Exercise each printed price, including ultimates above the starting loyalty.
        if (ability.Source.IsPresentOnBattlefield && ability.Source.GetEffectiveLoyalty() is { } loyalty
            && loyalty <= -ability.LoyaltyChange)
            ability.Source.Counters.Add(CounterType.Loyalty, 1 - ability.LoyaltyChange - loyalty);
        return game.ActAsync(player, new PriorityAction.ActivateLoyaltyAbility(ability, []));
    }

    private sealed class Table : IDisposable
    {
        private readonly List<string> _offered = [];
        private readonly Dictionary<string, int> _events = new(StringComparer.Ordinal);

        private readonly List<ITriggeredAbility> _printed;

        private Table(TestGame game, Card subject)
        {
            (Game, Subject) = (game, subject);
            _printed = [.. subject.Abilities.OfType<ITriggeredAbility>()];
        }

        /// <summary>The places on the card of its abilities that triggered.</summary>
        public HashSet<int> Triggered { get; } = [];

        public TestGame Game { get; }
        public Card Subject { get; }

        public static Table Set(string card, IReadOnlyDictionary<string, CardDefinition>? definitions, ZoneType zone, int seats, bool yes,
            IReadOnlyList<string> library, EntryBoard? board = null)
        {
            var deck = library.ToArray();
            var game = new TestGame(alice: new(Deck: deck), bob: new(Deck: deck), carol: seats > 2 ? new(Deck: deck) : null,
                dave: seats > 3 ? new(Deck: deck) : null, definitions: definitions);
            foreach (var player in game.Players)
            {
                var lands = board is null ? null : player == game.Alice ? board.Mine : board.Theirs;
                foreach (var other in lands is null ? Board : [.. Board.Except(Basics), .. lands]) game.Place(player, other);
                foreach (var other in new[] { "Grizzly Bears", "Lightning Bolt" })
                {
                    game.Place(player, other, ZoneType.Hand);
                    game.Place(player, other, ZoneType.Graveyard);
                }
                // A graveyard return can ask for an artifact or an enchantment.
                game.Place(player, "Mind Stone", ZoneType.Graveyard);
                game.Place(player, "Glorious Anthem", ZoneType.Graveyard);
                game.AddMana(player, Pool);
            }
            if (board is not null) game.Alice.LifeTotal = board.Life;
            game.SetTurn(game.Alice);
            var subject = game.Place(game.Alice, card, zone);
            (subject as Permanent)?.ClearSummoningSickness();
            // CR 700.2: exercise different sets of modes when the spell requires several.
            int[] modes = subject.Definition?.Faces[0].Spell?.Effect is EffectDef.Modal { Min: > 1 } modal
                ? Enumerable.Range(yes ? 0 : modal.Modes.Count - modal.Min, modal.Min).ToArray()
                : [yes ? 0 : 1];
            var row = EmbeddedCardRepository.Shared.GetByName(card);
            var clause = AdditionalCostSentence.Find(row?.OracleText);
            if (clause is not null && CardText.Families.CastCostRows.ReadRequired(clause) is [CostDef.Sacrifice sacrifice]
                && !sacrifice.AsAdditionalCost().CanPay(game.Alice))
                Families.RequiredCastPaymentFixture.Supply(game, game.Alice, Seq.Of<CostDef>(sacrifice));

            var table = new Table(game, subject);
            foreach (var player in game.Players)
            {
                var script = game.Script(player);
                script.OtherMode = yes ? 0 : 1;
                for (var i = 0; i < 40; i++) script.QueueYesNo(yes);
                for (var i = 0; i < 5; i++)
                {
                    script.QueueX(2);
                    script.QueueCardName(yes ? "Walking Ballista" : "Mutavault");
                    script.QueueModes(modes);
                }
                script.OtherTargets = request =>
                {
                    var candidates = request.LegalCandidates.OrderBy(Name, StringComparer.Ordinal).ToList();
                    table._offered.Add($"{request.MinTargets}..{request.MaxTargets} of " + string.Join(",", candidates.Select(Name)));
                    // The first object, and in the second round of games the last one.
                    if (!yes) candidates.Reverse();
                    return [.. candidates.Take(Math.Max(request.MinTargets, 1))];
                };
            }
            game.Services.EventBus.SubscribeAll(e =>
            {
                table._events[e.GetType().Name] = table._events.GetValueOrDefault(e.GetType().Name) + 1;
                if (e is TriggeredAbilityTriggeredEvent { Ability: var ability }
                    && table._printed.FindIndex(printed => ReferenceEquals(printed, ability) || printed.Id == ability.Id) is >= 0 and var place)
                    table.Triggered.Add(place);
            });
            return table;
        }

        private static string Name(object target) => target switch
        {
            Player player => player.Name,
            Permanent permanent => $"{permanent.Name}({permanent.Controller?.Name})",
            ICard card => card.Name,
            ISpell { Card: { } card } spell => $"{card.Name}({spell.Controller?.Name})",
            _ => target.GetType().Name,
        };

        public string Snapshot(bool compareBlocking)
        {
            var text = new StringBuilder(Unit().Replace(Id().Replace(
                StateFingerprint.Of(Game.Players, Game.Services.Stack, Game.Services.Triggers.PendingCount), ""), "${color}"));
            foreach (var player in Game.Players)
                foreach (var line in player.Zones.Battlefield.GetCards().OfType<Permanent>().Select(Characteristics).Order(StringComparer.Ordinal))
                    text.Append('\n').Append(line);
            if (compareBlocking)
                foreach (var permanent in Game.Players.SelectMany(player => player.Zones.Battlefield.GetCards())
                             .OfType<Permanent>().Where(permanent => permanent.IsEffectivelyCreature()))
                    text.Append('\n').Append(Name(permanent)).Append(" blocking capacity: ")
                        .Append(Game.Services.Effects.BlockingCapacity(permanent)?.ToString() ?? "unlimited");
            text.Append("\noffered: ").AppendJoin("; ", _offered);
            foreach (var player in Game.Players)
            {
                var script = Game.Script(player);
                text.Append($"\n{player.Name} was asked {script.YesNoAsked.Count} times and offered in the library: ")
                    .AppendJoin("; ", script.LibraryPicksSeen.Select(p => string.Join(",", p.Candidates.Select(c => c.Name).Order(StringComparer.Ordinal))));
                text.Append($"\n{player.Name} was asked to pay: ")
                    .AppendJoin("; ", script.PaymentsAsked.Select(request => $"{request.Mana.ToBraceString()} for {request.Source?.Name}"));
            }
            text.Append("\nevents: ").AppendJoin(", ", _events.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"{e.Key} {e.Value}"));
            if (Subject.Zone == ZoneType.Battlefield && Subject.Controller is { } controller)
                text.Append("\nmay activate: ").AppendJoin(", ", Activatable(Subject).Select(a => a switch
                {
                    IManaAbility mana => $"mana {mana.ManaGenerated} {mana.CanActivate()}",
                    IActivatedAbility activated => $"ability {activated.IsSorcerySpeed} {activated.CanActivateNow()}",
                    LoyaltyAbility loyalty => $"loyalty {loyalty.LoyaltyChange}",
                    _ => "",
                }).Order(StringComparer.Ordinal));
            if (Subject.Zone is ZoneType.Hand or ZoneType.Graveyard)
                text.Append("\noffered to cast: ").AppendJoin(", ", CastOptions.Candidates(Game.Alice, Game.Context(Game.Alice))
                    .Where(o => ReferenceEquals(o.Card, Subject)).Select(o => $"{o.Kind} {o.ManaCost} {o.Label}").Order(StringComparer.Ordinal));
            text.Append("\ncard: ").Append(Subject.Name).Append(' ').Append(Subject.ManaCost).Append(' ')
                .AppendJoin(' ', CurrentCharacteristics.Types(Subject).Order()).Append(' ').AppendJoin(' ', CardColors.GetColors(Subject).Order());
            if (CardNameChoice.ChosenFor(Subject) is { } chosen)
                text.Append("\nnamed: ").Append(chosen);
            return text.ToString();
        }

        private string Characteristics(Permanent permanent)
        {
            var now = Game.Services.Effects.Compute(permanent);
            var numbers = permanent is Creature creature ? $" {creature.Power}/{creature.Toughness}" : "";
            return $"{permanent.Name} ({permanent.Controller?.Name}){numbers} [{string.Join(",", now.Types.Order())}] " +
                $"[{string.Join(",", now.Subtypes.Select(t => t.ToString()).Order(StringComparer.Ordinal))}] " +
                $"{{{string.Join(",", now.Keywords.Order(StringComparer.Ordinal))}}} {string.Join(",", CardColors.GetColors(permanent).Order())}";
        }

        public void Dispose() => Game.Dispose();
    }
}
