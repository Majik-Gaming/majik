using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("The same printed damage line is played at two and four seats, with a near miss for each qualification.")]
[Trait("Category", "Guard")]
public sealed partial class WatchedDamagePrintedGames
{
    private static readonly string[] Library = Enumerable.Repeat("Forest", 12).ToArray();

    public static IEnumerable<object[]> Cards()
    {
        var family = new TriggeredLineFamily();
        foreach (var row in EmbeddedCardRepository.SharedRows)
        {
            if (row.OracleText?.Contains(" damage", StringComparison.Ordinal) != true || row.Layout != "normal")
                continue;
            if (!PrintedLines.Of(row).Any(line => line.Number > 0
                && family.Read(row, line) is { } read
                && TriggeredLineFamily.FrameOn(row, read)?.When is TriggerDef.WatchedDamage))
                continue;
            if (DefinitionGenerator.Generate(row).Card is { } generated && Readings(generated).Any())
                yield return [row.Name];
        }
    }

    private static IEnumerable<(GeneratedLine Line, TriggeredAbilityDef Ability)> Readings(GeneratedCard card) =>
        from line in card.Lines
        from ability in line.Abilities.OfType<TriggeredAbilityDef>()
        where ability.When is TriggerDef.WatchedDamage
        select (line, ability);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [Validates("Backfire", 1)]
    [Validates("Binding Agony", 1)]
    [Validates("Frozen Solid", 1), Validates("Frozen Solid", 2)]
    [Validates("Giant's Skewer", 1)]
    [Validates("Sleep Magic", 1), Validates("Sleep Magic", 3)]
    [Validates("Druid's Call", 1)]
    [Validates("Guilty Conscience", 1)]
    [Validates("Ragged Veins", 2)]
    [Validates("Spiteful Shadows", 1)]
    [Validates("Visions of Brutality", 2)]
    public async Task EachPrintedDamageLinePlaysAtTwoAndFourSeats(string card)
    {
        var generated = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(card)!).Card!;
        foreach (var (line, ability) in Readings(generated))
        {
            var reading = PrintedHit(TriggeredLineProof.Line(line.Reading), ability);
            foreach (var seats in new[] { 2, 4 })
            {
                await Play(generated, ability, reading, seats, Miss.None);
                if (reading.HasDamageAmount)
                    await Play(generated, ability, reading, seats, Miss.None, extraDamage: 2);
                foreach (var miss in reading.NearMisses())
                    await Play(generated, ability, reading, seats, miss);
            }
        }
    }

    private enum Miss { None, Prevented, Dealer, Recipient, DealerController, RecipientController, DealerType, RecipientType,
        Color, Kind, Amount, Condition, Tapped, TappedAfter, Turn, Declined }

    private sealed record HitWords(string Dealer, string Recipient, string Damage, string Instruction,
        bool DuringTurn, bool Untapped, bool Optional, bool Once)
    {
        internal bool Combat => Damage.StartsWith("combat", StringComparison.Ordinal);
        internal bool AsksPayment => Instruction.StartsWith("you may pay ", StringComparison.Ordinal);
        internal bool HasDamageAmount => Instruction.Contains("that many", StringComparison.Ordinal)
            || Instruction.Contains("that much", StringComparison.Ordinal)
            || Instruction.Contains("that amount", StringComparison.Ordinal);
        internal bool Delirium => Instruction.StartsWith("if there are four or more card types", StringComparison.Ordinal);
        internal bool Noncombat => Damage.StartsWith("noncombat", StringComparison.Ordinal);
        internal bool GroupedDealers => Dealer.StartsWith("one or more", StringComparison.Ordinal);
        internal int Amount => int.TryParse(Regex.Match(Damage, @"(\d+) or more damage").Groups[1].Value, out var threshold)
            ? threshold : 2;

        internal static HitWords Of(string line)
        {
            var abilityWord = line.IndexOf(" — ", StringComparison.Ordinal);
            if (abilityWord >= 0 && abilityWord < line.IndexOf(", ", StringComparison.Ordinal))
                line = line[(abilityWord + 3)..];
            var comma = line.IndexOf(", ", StringComparison.Ordinal);
            var head = line[(line.StartsWith("Whenever ", StringComparison.Ordinal) ? 9 : 5)..comma];
            var instruction = line[(comma + 2)..];
            var duringTurn = head.EndsWith(" during your turn", StringComparison.Ordinal);
            if (duringTurn) head = head[..^" during your turn".Length];
            var active = Regex.Match(head, @" deals? ");
            if (active.Success)
            {
                var rest = head[(active.Index + active.Length)..];
                var to = rest.IndexOf(" to ", StringComparison.Ordinal);
                return Build(head[..active.Index], to < 0 ? "" : rest[(to + 4)..], to < 0 ? rest : rest[..to]);
            }
            var dealt = Regex.Match(head, @"(?: becomes tapped or is| is| are|'re) dealt ");
            Assert.True(dealt.Success, head);
            var damage = head[(dealt.Index + dealt.Length)..];
            return Build(damage.EndsWith(" by a single source", StringComparison.Ordinal) ? "a source" : "",
                head[..dealt.Index], damage);

            HitWords Build(string dealer, string recipient, string damage) =>
                new(dealer, recipient, damage, instruction, duringTurn,
                    Regex.IsMatch(instruction, @"^if (?:this artifact|~) is untapped, "),
                    instruction.Contains("you may ", StringComparison.Ordinal),
                    instruction.Contains("This ability triggers only once each turn", StringComparison.Ordinal));
        }

        internal IEnumerable<Miss> NearMisses()
        {
            yield return Miss.Prevented;
            if (IsHost(Dealer) || IsSelf(Dealer)) yield return Miss.Dealer;
            if (Delirium) yield return Miss.Condition;
            if (IsHost(Recipient) || IsSelf(Recipient)) yield return Miss.Recipient;
            if (HasController(Dealer)) yield return Miss.DealerController;
            if (HasController(Recipient)) yield return Miss.RecipientController;
            if (RequiresType(Dealer)) yield return Miss.DealerType;
            if (RequiresType(Recipient) || PlayerSubject(Recipient)) yield return Miss.RecipientType;
            if (Dealer.Contains("red source", StringComparison.Ordinal)) yield return Miss.Color;
            if (Combat || Noncombat) yield return Miss.Kind;
            if (Damage.Contains("or more", StringComparison.Ordinal)) yield return Miss.Amount;
            if (Untapped)
            {
                yield return Miss.Tapped;
                yield return Miss.TappedAfter;
            }
            if (DuringTurn) yield return Miss.Turn;
            if (Optional) yield return Miss.Declined;
        }
    }

    private static HitWords PrintedHit(string line, TriggeredAbilityDef ability)
    {
        var hit = HitWords.Of(line);
        return ability.When switch
        {
            TriggerDef.WatchedDamage { By.Kind: DamageSubjectKind.Self } => hit with { Dealer = "~" },
            TriggerDef.WatchedDamage { To.Kind: DamageSubjectKind.Self } => hit with { Recipient = "~" },
            _ => hit,
        };
    }

    private static bool IsHost(string words) => words.StartsWith("enchanted ", StringComparison.Ordinal)
        || words.StartsWith("equipped ", StringComparison.Ordinal);
    private static bool IsSelf(string words) => words is "this creature" or "this artifact" or "this enchantment" or "~";
    private static bool PlayerSubject(string words) => words is "you" or "an opponent" or "a player" or "another player"
        || words.StartsWith("one or more", StringComparison.Ordinal) && words.Contains("opponent", StringComparison.Ordinal);
    private static bool HasController(string words) => words is "you" or "another player"
        || words.Contains("opponent", StringComparison.Ordinal) || words.Contains("you control", StringComparison.Ordinal);
    private static bool SpellSubject(string words) => words.Contains("spell", StringComparison.Ordinal);
    private static bool RequiresType(string words) => !IsHost(words) && !IsSelf(words)
        && (words.StartsWith("a creature", StringComparison.Ordinal) || words.StartsWith("a noncreature", StringComparison.Ordinal)
            || SpellSubject(words) || TypeOf(words) is not null);

    private static CardSubtype? TypeOf(string words)
    {
        if (words.StartsWith("one or more ", StringComparison.Ordinal))
            return AffectedGroupFamily.SubtypeByPlural(words.Split(' ')[3]);
        var noun = words.Split(' ').Skip(1).FirstOrDefault();
        return noun is not null && Enum.TryParse<CardSubtype>(noun, out var type) ? type : null;
    }

    private static async Task Play(GeneratedCard card, TriggeredAbilityDef ability, HitWords words, int seats, Miss miss, int extraDamage = 0)
    {
        using var game = Table.New(deck: Library, atLeast: seats);
        var source = NamedCardFactory.DeclaredDefinitionOf(card.Card) is not null
            ? (Permanent)game.Game.CreateCard(game.Alice, card.Card)
            : (Permanent)DefinitionBuild.Build(card.Definition, game.Alice);
        await Play(game, source, ability, words, miss, extraDamage: extraDamage);
    }

    internal static Task PlayDeclared(TestGame game, string name, TriggeredAbilityDef ability, string line)
    {
        var table = Table.Of(game);
        var staged = table.Variant is Variant.ControlChange or Variant.Copy;
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var source = staged && printed.TypeLine?.Contains("Aura", StringComparison.Ordinal) == true
            ? StageAura(game, table, printed) : staged ? table.Put(name) : (Permanent)game.Game.CreateCard(table.You, name);
        return Play(game, source, ability, PrintedHit(line, ability), Miss.None, staged: staged);
    }

    internal static Permanent StageAura(TestGame game, Table table, CardEntity printed)
    {
        var ownHost = PrintedLines.Of(printed).Any(line => line.RecordText == "Enchant creature you control");
        var host = new WatchedCreatureFixtures.Creature(Toughness: 15).Place(game, ownHost ? table.Owner : table.Foe);
        var aura = (Permanent)game.Place(table.Owner, printed.Name, ZoneType.Hand);
        var manager = game.Services.Triggers;
        var beforeEntry = manager.PendingCount;
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, table.Owner,
            auraEntry: AuraEntry.AttachedTo(host));
        if (table.Variant == Variant.Copy)
        {
            var copyHost = ownHost
                ? new WatchedCreatureFixtures.Creature(Toughness: 15).Place(game, table.You) : host;
            var token = Assert.Single(TokenFactory.CreateCopies(aura, table.You, zones: game.Services.Zones,
                auraEntry: AuraEntry.AttachedTo(copyHost)));
            ScenarioKit.Leave(game, aura, ZoneType.Exile);
            aura = token;
        }
        else if (table.Variant == Variant.ControlChange)
        {
            if (ownHost) host.ChangeController(table.You);
            aura.ChangeController(table.You);
        }
        manager.Withdraw(manager.QueuedSince(beforeEntry));
        Assert.Same(table.You, aura.Controller);
        Assert.NotNull(aura.AttachedTo);
        return aura;
    }

    internal static async Task PlayFrame(TestGame game, LineReading line, TriggeredAbilityDef expected,
        TriggeredAbilityDef? played, bool sourceLeaves, bool prevented)
    {
        var words = PrintedHit(TriggeredLineProof.Line(line), expected);
        await InFixture(game, prevented ? Miss.Prevented : Miss.None, sourceLeaves);
        if (!prevented && !sourceLeaves && words.HasDamageAmount)
        {
            using var second = Table.New(deck: Library, atLeast: 2);
            await InFixture(second, Miss.None, false, extraDamage: 2);
        }
        if (!prevented && !sourceLeaves && played is not null && played != expected)
            foreach (var miss in words.NearMisses())
            {
                using var decoy = Table.New(deck: Library, atLeast: 2);
                await InFixture(decoy, miss, false);
            }

        Task InFixture(TestGame table, Miss miss, bool leave, int extraDamage = 0)
        {
            var definition = IsHost(words.Dealer) || IsHost(words.Recipient)
                ? CardDefinition.Artifact("Fixture Source", "")
                : CardDefinition.Creature("Fixture Source", "", 2, 15);
            if (played is not null) definition.WithAbility(played);
            var source = (Permanent)DefinitionBuild.Build(definition.Build(), table.Alice);
            return Play(table, source, expected, words, miss, fixture: true, sourceLeaves: leave, extraDamage: extraDamage);
        }
    }

    private static async Task Play(TestGame game, Permanent source, TriggeredAbilityDef ability, HitWords words, Miss miss,
        bool fixture = false, bool sourceLeaves = false, bool staged = false, int extraDamage = 0)
    {
        var you = source.Controller ?? source.Owner!;
        var foe = game.Players[^1];
        if (foe == you) foe = game.Players[^2];
        game.SetTurn(you);
        var host = await PlaceWatcher(game, source, you, foe, words, fixture || staged);
        if (miss == Miss.Turn) game.SetTurn(foe);
        if (!fixture)
            game.Services.Triggers.AddAbilitySuppression(source, firing => firing is TriggeredAbility
                { Program: TriggerProgram.FrameProgram program } && firing.Source == source && program.Frame != ability);

        var dealer = Operand(words.Dealer, true, Miss.Dealer, Miss.DealerController, Miss.DealerType);
        var recipient = Operand(words.Recipient, false, Miss.Recipient, Miss.RecipientController, Miss.RecipientType);
        if (miss == Miss.Prevented)
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>((hit, _) =>
                ReferenceEquals(hit.Source, dealer), (_, _) => null));
        if (miss == Miss.Tapped) source.Tap();
        if (words.Delirium)
        {
            foreach (var graveyardCard in new[] { "Forest", "Lightning Bolt", "Sol Ring" })
                game.Place(you, graveyardCard, ZoneType.Graveyard);
            if (miss != Miss.Condition) game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        }
        var amount = miss == Miss.Amount ? words.Amount - 1 : words.Amount + extraDamage;
        var combat = miss == Miss.Kind ? words.Noncombat : words.Combat;
        var otherRecipient = words.Recipient.StartsWith("one or more", StringComparison.Ordinal) && miss is Miss.None or Miss.Declined
            && (recipient is not Player || game.Players.Count > 2)
            ? game.Players.First(seat => seat != you && seat != recipient) : null;
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(recipient, amount, (Card)dealer, combat);
            if (otherRecipient is not null) DamageFunnel.Deal(otherRecipient, amount, (Card)dealer, combat);
            if (words.GroupedDealers && miss is Miss.None or Miss.Declined)
            {
                var ally = new WatchedCreatureFixtures.Creature(Type: TypeOf(words.Dealer)).Place(game, you);
                DamageFunnel.Deal(recipient, amount, ally, combat);
                amount *= 2;
            }
            if (miss == Miss.None && words.Recipient == "you" && words.Dealer.Length == 0)
            {
                var second = new WatchedCreatureFixtures.Creature().Place(game, foe);
                DamageFunnel.Deal(recipient, 1, second, combat);
                amount++;
            }
        }

        var fires = miss is Miss.None or Miss.Declined or Miss.TappedAfter;
        var pending = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Where(item => item.Source == source);
        if (fires)
        {
            var firing = Assert.Single(pending);
            Assert.Equal(otherRecipient is null ? amount : amount * 2, firing.TriggeringAmount);
        }
        else Assert.False(pending.Any(), $"{source.Name}: {miss} fired.");
        if (miss == Miss.TappedAfter) source.Tap();
        if (words.AsksPayment && miss is Miss.None or Miss.Declined)
        {
            var cost = Regex.Match(words.Instruction, @"^you may pay ((?:\{[^}]+\})+)").Groups[1].Value;
            var lands = Enumerable.Range(0, ValueObjects.ManaCost.Parse(cost).CheapestTotal)
                .Select(_ => game.Place(you, "Forest")).ToArray();
            game.Script(you).QueueYesNo(miss != Miss.Declined);
            if (miss != Miss.Declined) game.Script(you).QueueManaFrom(lands);
        }
        else if (words.Optional && ability.Effect is not EffectDef.MayPutFromHand && miss is Miss.None or Miss.Declined)
            game.Script(you).QueueYesNo(miss != Miss.Declined);
        var check = WatchPlayerInstruction(game, source, recipient, words, miss == Miss.Declined)
            ?? Watch(game, source, (Card)dealer, recipient, words);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        if (!sourceLeaves || !ChangesSource(words.Instruction))
            check(miss == Miss.None ? otherRecipient is null ? amount : amount * 2 : 0);
        if (sourceLeaves) Assert.Equal(ZoneType.Exile, source.Zone);
        if (words.Optional && !words.AsksPayment && ability.Effect is not EffectDef.MayPutFromHand
            && miss is Miss.None or Miss.Declined)
            Assert.Single(game.Script(you).YesNoAsked);
        if (!sourceLeaves && words.Once && miss == Miss.None)
        {
            var sameTurn = Watch(game, source, (Card)dealer, recipient, words);
            DamageFunnel.Deal(recipient, words.Amount, (Card)dealer, combat);
            Assert.Empty(pending);
            await game.ResolveAsync();
            sameTurn(0);

            game.SetTurn(you, turn: 2);
            var nextTurn = Watch(game, source, (Card)dealer, recipient, words);
            DamageFunnel.Deal(recipient, words.Amount, (Card)dealer, combat);
            Assert.Single(pending);
            await game.ResolveAsync();
            nextTurn(words.Amount);
        }
        if (!fixture && !staged && miss == Miss.None && source.IsPresentOnBattlefield)
        {
            game.Services.Triggers.RemoveSourceSuppression(source);
            await PlaySiblingInteraction(game, source, host, foe);
        }

        object Operand(string noun, bool dealing, Miss wrongObject, Miss wrongController, Miss wrongType)
        {
            if (IsHost(noun) && miss != wrongObject) return host!;
            if (IsSelf(noun) && miss != wrongObject) return source;
            var yours = noun == "you" || noun.Contains("you control", StringComparison.Ordinal);
            if (miss == wrongController) yours = !yours;
            var controller = yours ? you : foe;
            if (PlayerSubject(noun) && miss != wrongType) return controller;
            if (SpellSubject(noun) && miss != wrongType)
                return game.Place(controller, "Lightning Bolt", ZoneType.Stack);
            if (noun.StartsWith("a noncreature", StringComparison.Ordinal) ? miss != wrongType
                : RequiresType(noun) && TypeOf(noun) is null && miss == wrongType && !SpellSubject(noun))
                return game.Place(controller, DefinitionBuild.Build(CardDefinition.Artifact("Fixture artifact", "").Build(), controller));
            var mana = dealing && noun.Contains("red source", StringComparison.Ordinal) && miss != Miss.Color ? "{R}" : "";
            return new WatchedCreatureFixtures.Creature(Toughness: 15, Mana: mana, Type: miss == wrongType ? null : TypeOf(noun))
                .Place(game, controller);
        }
    }

    private static bool ChangesSource(string words) =>
        words.StartsWith("sacrifice ", StringComparison.OrdinalIgnoreCase)
        || words.Contains(" gets ", StringComparison.Ordinal)
        || words.Contains(" counters on this ", StringComparison.Ordinal)
        || words.Contains(" counter on this ", StringComparison.Ordinal)
        || words.Contains(" counters on ~", StringComparison.Ordinal)
        || words.Contains(" counter on ~", StringComparison.Ordinal);

    private static async Task<Permanent?> PlaceWatcher(TestGame game, Permanent source, Player you, Player foe, HitWords words,
        bool fixture)
    {
        if (fixture)
        {
            if (!source.IsPresentOnBattlefield) game.Place(you, source);
            if (!IsHost(words.Dealer) && !IsHost(words.Recipient)) return null;
            if (source.AttachedTo is Permanent existing) return existing;
            var attached = new WatchedCreatureFixtures.Creature(Toughness: 15).Place(game, foe);
            source.AttachTo(attached);
            return attached;
        }
        if (!IsHost(words.Dealer) && !IsHost(words.Recipient))
        {
            game.Place(you, source);
            return null;
        }

        var row = EmbeddedCardRepository.Shared.GetByName(source.Name)!;
        var lines = PrintedLines.Of(row);
        var equip = lines.Select(line => line.RecordText).FirstOrDefault(line => line.StartsWith("Equip {", StringComparison.Ordinal));
        var hostOwner = equip is not null || lines.Any(line => line.RecordText == "Enchant creature you control") ? you : foe;
        var host = new WatchedCreatureFixtures.Creature(Toughness: 15).Place(game, hostOwner);
        var attachmentBonus = lines.Select(line => line.RecordText).FirstOrDefault(line =>
            line.StartsWith("Equipped creature gets ", StringComparison.Ordinal) || line.StartsWith("Enchanted creature gets ", StringComparison.Ordinal));
        var change = attachmentBonus is null ? null : TurnChangeWords.Of(attachmentBonus).Watch(host);
        if (equip is null)
        {
            game.Place(you, source, ZoneType.Hand);
            game.AddMana(you, row.ManaCost!);
            Assert.True(await game.CastAsync(you, source, host), CardImplementation.RefusalOf(source.Name)?.ToString());
        }
        else
        {
            game.Place(you, source);
            game.AddMana(you, equip["Equip ".Length..]);
            Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<EquipActivatedAbility>()), host));
        }
        await game.ResolveAsync();
        Assert.Same(host, source.AttachedTo);
        change?.Invoke(1);
        if (lines.Any(line => line.RecordText.Contains("doesn't untap", StringComparison.Ordinal)))
            Assert.True(game.Services.Effects.PreventsUntapDuringStep(host));
        if (lines.Any(line => line.RecordText == "When this Aura enters, tap enchanted creature."))
            Assert.True(host.IsTapped);
        if (lines.Any(line => line.RecordText == "Equipped creature can't be blocked."))
        {
            var blocker = new WatchedCreatureFixtures.Creature().Place(game, foe);
            Assert.False(BlockLegality.CanBlock(blocker, host, out var reason));
            Assert.Equal("attacker can't be blocked", reason);
        }
        return host;
    }
}
