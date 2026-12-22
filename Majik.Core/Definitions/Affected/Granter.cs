using System.Collections;
using System.Reflection;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>The object that gave this quoted ability, where the quote names it (CR 201.5a): that very object, only
    /// while it is on the battlefield (CR 400.7). No name is compared, so a granter that is a copy under another name is
    /// still found and a second permanent of the same name is not.</summary>
    internal sealed record Granter : Affected
    {
        internal override bool OnlyWhileACreature => false;

        internal override string? SourceIn(DefinitionSourceWriter writer) => "new Affected.Granter()";

        internal override IReadOnlyList<object> Resolve(EffectContext context)
        {
            var named = context.Resolution.Granter ?? throw new InvalidOperationException(
                $"{context.SourceName}: only an ability a static ability granted has a granter (CR 201.5a).");
            // TryGet answers for that object only: never a later object of the card (CR 400.7).
            return context.Controller.Game?.TryGet(named) is Cards.Permanent
                { Zone: Zones.ZoneType.Battlefield } granter
                ? [granter]
                : [];
        }

        /// <summary>Whether any instruction of <paramref name="node"/>, however deep, names the granter. Read off the stored
        /// data, so an instruction that holds other instructions needs no code of its own.</summary>
        internal static bool IsNamedBy(IDefinitionData node)
        {
            if (node is Granter) return true;
            for (var type = node.GetType(); type != typeof(object); type = type.BaseType!)
                foreach (var field in type.GetFields(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType.IsPrimitive || field.FieldType.IsEnum || field.FieldType == typeof(string)) continue;
                    var value = field.GetValue(node);
                    if (value is IDefinitionData data)
                    {
                        if (IsNamedBy(data)) return true;
                    }
                    else if (value is IEnumerable items and not string)
                    {
                        foreach (var item in items)
                            if (item is IDefinitionData child && IsNamedBy(child)) return true;
                    }
                }
            return false;
        }
    }
}
