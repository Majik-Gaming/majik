using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttachSourceInstructionGame : TriggerInstructionGame
{
    private const string Targeted = "attach this Equipment to target creature you control";
    internal override string Id => "attach-source";
    internal override IReadOnlyList<string> Words => [Targeted];

    // This product cell uses a real Equipment. The other entry, death, draw and celebration
    // cases are played from their printed lines below.
    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        at is SelfEntryEventGame ? ["When this Equipment enters"] : [];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var (target, check) = WatchTargets(game, you, words[(words.LastIndexOf(" to ", StringComparison.Ordinal) + 4)..]);
        return count =>
        {
            if (count > 0) check();
            Assert.Same(count == 0 ? null : target, source.AttachedTo);
        };
    }

    internal static async Task<bool?> Asked(CardEntity card, string line)
    {
        if (!line.Contains("attach ", StringComparison.Ordinal)
            || NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces is not [var face]
            || face.Abilities.OfType<TriggeredAbilityDef>().FirstOrDefault(frame =>
                (frame.Optional || frame.Effect is EffectDef.MayPay) && MoveOf(frame) is not null) is not { } attachment)
            return null;
        var reading = PrintedLines.Of(card).Select(printed => new TriggeredLineFamily().Read(card, printed))
            .OfType<LineReading>().Single(read => TriggeredLineFamily.FrameOn(card, read) == attachment);
        using var game = Table.New(deck: ScenarioKit.Library);
        var table = Table.Of(game);
        await PlayCard(game, table, card.Name, reading, attachment);
        var script = game.Script(table.You);
        return script.YesNoAsked.Count > 0 || script.PaymentsAsked.Count > 0;
    }

    internal static EffectDef.AttachSource? MoveOf(TriggeredAbilityDef? frame) =>
        (frame?.Effect is EffectDef.MayPay paid ? paid.Then : frame?.Effect) as EffectDef.AttachSource;

    internal static Task PlayReading(TestGame game, LineReading printed, TriggeredAbilityDef expected,
        TriggeredAbilityDef? installed, bool sourceLeaves, bool deathReplaced = false)
    {
        var aura = MoveOf(expected)?.PrintedSource == "this Aura";
        var fixture = aura
            ? CardDefinition.Enchantment("Attachment", "").WithSubtype(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
            : CardDefinition.Artifact("Attachment", "").WithSubtype(CardSubtype.Equipment);
        if (installed is not null) fixture.WithAbility(installed);
        var card = (Permanent)DefinitionBuild.Build(fixture.Build(), game.Alice);
        return Play(game, game.Alice, printed, expected,
            old => { game.Place(game.Alice, card); if (aura) card.AttachTo(old); return card; },
            () => game.Enter(game.Alice, card), sourceLeaves, deathReplaced);
    }

    internal static Task PlayCard(TestGame game, Table table, string name, LineReading printed, TriggeredAbilityDef expected) =>
        Play(game, table.You, printed, expected,
            old =>
            {
                var source = table.Put(name);
                if (MoveOf(expected)?.PrintedSource == "this Aura") source.AttachTo(old);
                return source;
            },
            () => TriggeredLineProofTests.Entry(game, table, name), sourceLeaves: false);

    private static async Task Play(TestGame game, Player you, LineReading printed, TriggeredAbilityDef frame,
        Func<Permanent, Permanent> put, Func<Permanent> enter, bool sourceLeaves, bool deathReplaced = false)
    {
        var old = MakeBearer(game, you, "creature");
        var targeted = MoveOf(frame)!.Bearer is Affected.Target;
        var words = TriggeredLineProof.Line(printed);
        var destination = words[(words.LastIndexOf(" to ", StringComparison.Ordinal) + 4)..];
        var head = words[..words.IndexOf(", ", StringComparison.Ordinal)];
        var actor = head.Contains("an opponent controls", StringComparison.Ordinal)
            ? game.Players.Last(seat => seat != you) : you;
        (Permanent? target, Action? check) = targeted ? WatchTargets(game, you, destination) : (null, null);
        if (frame.Optional || frame.Effect is EffectDef.MayPay) game.Script(you).QueueYesNo(true);
        if (frame.Effect is EffectDef.MayPay) game.Place(you, "Forest");

        var source = frame.When is TriggerDef.EntersSelf ? enter() : put(old);
        if (deathReplaced)
        {
            await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
            source.AttachTo(old);
            DiesDrawProof.Kill(game, old);
            Assert.Equal(ZoneType.Exile, old.Zone);
            Assert.Equal(0, game.Services.Triggers.PendingCount);
            return;
        }
        switch (frame.When)
        {
            case TriggerDef.ObjectEnters:
                target = MakeBearer(game, actor, head, enters: true);
                break;
            case TriggerDef.ObjectLeaves:
                var exiled = MakeBearer(game, you, "creature");
                source.AttachTo(exiled);
                game.Leave(exiled, ZoneType.Exile);
                Assert.Equal(0, game.Services.Triggers.PendingCount);
                source.AttachTo(old);
                DiesDrawProof.Kill(game, old);
                break;
            case TriggerDef.PlayerDraws:
                game.SetTurn(you);
                using (game.Game.EnterScope()) Assert.Single(Fx.DrawCardsForTests(you, 1));
                Assert.Equal(0, game.Services.Triggers.PendingCount);
                using (game.Game.EnterScope()) Assert.Single(Fx.DrawCardsForTests(you, 1));
                break;
            case TriggerDef.YourStep { Step: StepStateType.BeginningOfCombat }:
                game.SetTurn(you);
                game.Enter(you, "Grizzly Bears");
                game.Enter(you, "Grizzly Bears");
                if (sourceLeaves) game.Leave(source, ZoneType.Exile);
                await game.BeginStepAsync(StepStateType.BeginningOfCombat);
                break;
        }
        if (sourceLeaves && source.IsPresentOnBattlefield) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        if (!sourceLeaves) check?.Invoke();
        Assert.Same(sourceLeaves ? null : target, source.AttachedTo);
        if (!sourceLeaves) Assert.Contains(source, target!.Attachments);
    }

    private static (Permanent Target, Action Check) WatchTargets(TestGame game, Player you, string destination)
    {
        var target = MakeBearer(game, you, destination);
        var opponent = MakeBearer(game, game.Players.First(seat => seat != you), destination);
        var excludedKind = destination.Contains("non-Human", StringComparison.Ordinal) ? MakeBearer(game, you, "Human")
            : destination.Contains("Dwarf", StringComparison.Ordinal) || destination.Contains("Knight", StringComparison.Ordinal)
                || destination.Contains("legendary", StringComparison.Ordinal) ? MakeBearer(game, you, "creature") : null;
        IReadOnlyList<object>? offered = null;
        game.Script(you).QueueTargetChoice(request =>
        {
            offered = request.LegalCandidates;
            return offered.Contains(target) ? [target] : offered.Take(request.MinTargets).ToArray();
        });
        return (target, () =>
        {
            Assert.NotNull(offered);
            Assert.Contains(target, offered);
            if (destination.Contains("you control", StringComparison.Ordinal)) Assert.DoesNotContain(opponent, offered);
            else Assert.Contains(opponent, offered);
            if (excludedKind is not null) Assert.DoesNotContain(excludedKind, offered);
        });
    }

    private static Permanent MakeBearer(TestGame game, Player player, string words, bool enters = false)
    {
        var definition = CardDefinition.Creature("Attachment Bearer", "", 2, 3);
        if (words.Contains("legendary", StringComparison.Ordinal)) definition.WithSupertype(CardSupertype.Legendary);
        foreach (var word in words.Split(' '))
            if (Enum.TryParse<CardSubtype>(word.TrimEnd('.'), out var subtype)) definition.WithSubtype(subtype);
        var bearer = (Permanent)DefinitionBuild.Build(definition.Build(), player);
        return enters ? game.Enter(player, bearer) : game.Place(player, bearer);
    }
}
