using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(StaticAttackProtectionFamily.FamilyName)]
public sealed class StaticAttackProtectionInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private static readonly StaticAttackProtectionFamily Family = new();

    public static TheoryData<string> Cards() => Family.Cards();
    public static IPlaysLine LineGame => new CardLineGame(Play);

    public static bool Plays(CardEntity card, PrintedLine line) =>
        NamedCardFactory.DefinitionOf(card.Name)?.Faces is [var face]
        && Family.Read(card, line) is { } reading && Family.Define(reading) is [RuleEffects.StaticAttackRule frame]
        && face.Abilities.Contains(frame)
        && frame.Definition.Affects is AttachedToSelector or ZoneSelector;

    internal static bool SelectsAura(CardEntity card) =>
        card.TypeLine.Contains("Aura", StringComparison.Ordinal)
        && PrintedLines.Of(card).Any(line => Family.Read(card, line) is not null && Plays(card, line));

    internal static Task PlayEnchantLine(string name) => Play(name, Family.LinesOf(name));

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory, MemberData(nameof(Cards))]
    public Task ThePrintedAbilityProtectsItsCurrentController(string name) => Play(name, Family.LinesOf(name));

    private static async Task Play(string name, IReadOnlyList<FoundLine> lines)
    {
        Assert.NotEmpty(lines);
        foreach (var seats in new[] { 2, 4 })
            foreach (var line in lines)
                await PlayAt(name, Assert.IsType<RuleEffects.StaticAttackRule>(Assert.Single(Family.Define(line.Reading)!.Value)), seats);
    }

    private static async Task PlayAt(string name, RuleEffects.StaticAttackRule frame, int seats)
    {
        using var game = Table.New(atLeast: seats);
        seats = game.Players.Count;
        var effects = game.Services.Effects;
        var attached = frame.Definition.Affects is AttachedToSelector;
        var attackerName = frame.Definition.Affects switch
        {
            ZoneSelector { Filter: ObjectFilter.And { B: ObjectFilter.WithKeyword { Keyword: "flying" or "Flying" } } } => "Wind Drake",
            ZoneSelector { Filter: ObjectFilter.And { B: ObjectFilter.HasColor { Color: ManaColor.Black } } } => "Typhoid Rats",
            _ => "Grizzly Bears",
        };
        var attacker = Put(game, game.Bob, attackerName);
        var other = Put(game, game.Bob, "Hill Giant");
        var friendly = Put(game, game.Alice, "Grizzly Bears");
        var walker = (Permanent)game.Place(game.Alice, "Jace Beleren");
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, card.ManaCost!);
        Assert.True(await game.CastAsync(game.Alice, card, attached ? [attacker] : []),
            string.Join(Environment.NewLine, game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();
        if (attached) Assert.Same(attacker, card.AttachedTo);

        var rule = Assert.IsType<RuleChange.ForbidsAttack>(((LayerPart.Rule)frame.Definition.Parts.Single()).Change);
        var condition = rule.When == ObjectFilter.YouAreTheMonarch;
        if (condition) Assert.Same(game.Alice, game.Game.Monarch);
        Assert.NotNull(effects.ForbiddenAttack(attacker, game.Alice));
        Assert.Equal((rule.Attacked & AttackedKinds.Planeswalker) != 0, effects.ForbiddenAttack(attacker, walker) is not null);
        Assert.Equal(!attached && frame.Definition.Affects is ZoneSelector { Filter: ObjectFilter.HasCardType },
            effects.ForbiddenAttack(other, game.Alice) is not null);

        if (seats == 4)
        {
            var request = Request(game, game.Bob);
            Assert.Equal(game.Players.Skip(2), request.DefendersFor(attacker).OfType<Player>());
            Assert.Contains("508.1c", request.Check(new CombatPlan([new(attacker, game.Alice)])));
            Assert.Null(request.Check(new CombatPlan([new(attacker, game.Carol)])));
        }
        if (frame.Bonus is { } bonus)
            Assert.Equal((2 + bonus.Power, 2 + bonus.Toughness), (attacker.GetEffectivePower(), attacker.GetEffectiveToughness()));
        if (frame.GrantedKeywordName is { } keyword) Assert.True(attacker.HasEffectiveKeyword(keyword));
        if (card.Definition!.Faces[0].Abilities.Any(ability => ability is RuleEffects.BlockPairRule))
        {
            Assert.False(BlockLegality.CanBlock(attacker, friendly, effects));
            Assert.True(BlockLegality.CanBlock(attacker, other, effects));
        }
        if (card.Definition.Faces[0].Abilities.OfType<TriggeredAbilityDef>()
            .SingleOrDefault(trigger => trigger.Effect is EffectDef.CreateCreatureTokens)?.Effect
            is EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed count } tokens)
        {
            await game.BeginStepAsync(StepStateType.End);
            await game.ResolveAsync();
            var created = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(permanent => permanent.IsToken).ToArray();
            Assert.Equal(count.Value, created.Length);
            Assert.All(created, token =>
            {
                Assert.Equal((tokens.Power, tokens.Toughness), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                Assert.True(token.Subtypes.SequenceEqual(tokens.Subtypes));
            });
        }

        var newController = seats == 4 ? game.Carol : game.Bob;
        effects.Register(ControlEffects.Gain(card, newController));
        Assert.Null(effects.ForbiddenAttack(attacker, game.Alice));
        Assert.Equal(!condition, effects.ForbiddenAttack(attacker, newController) is not null);
        if (condition)
        {
            game.Game.BecomeMonarch(newController);
            Assert.NotNull(effects.ForbiddenAttack(attacker, newController));
        }
        var remove = AbilityEffects.LoseAll(card);
        effects.Register(remove);
        Assert.Null(effects.ForbiddenAttack(attacker, newController));
        effects.Unregister(remove);
        Assert.NotNull(effects.ForbiddenAttack(attacker, newController));
        game.Leave(card, ZoneType.Graveyard);
        Assert.Null(effects.ForbiddenAttack(attacker, newController));
    }

    private static Permanent Put(TestGame game, Player owner, string name)
    {
        var permanent = (Permanent)game.Place(owner, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static AttackRequest Request(TestGame game, Player attacker) => new(attacker,
        CombatDeclarationRules.EligibleAttackers(attacker, game.Players, game.Services.Effects), game.Players,
        game.Services.Effects, game.Services.AttackRestrictions);
}
