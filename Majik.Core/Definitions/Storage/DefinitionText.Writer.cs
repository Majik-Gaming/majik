using System.Globalization;
using System.Text;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions.Storage;

internal static partial class DefinitionText
{
    private const int Version = 1;
    private const string TagMember = "$type";
    private const string DefaultArray = "Default";
    private static DefinitionSchema Schema => DefinitionSchema.Shared;

    internal static byte[] Write(string classKey, CardDefinition definition)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(classKey);
        return Render(new Group('{', [
            new("version", new Literal(Version.ToString(CultureInfo.InvariantCulture))),
            new("classKey", new Literal(Quote(classKey))),
            new("name", new Literal(Quote(definition.Name))),
            new("definition", Encode(Schema, typeof(CardDefinition), definition, definition.Name)),
        ]));
    }

    internal static byte[] WriteValue(Type slot, object? value, DefinitionSchema? schema = null) =>
        Render(Encode(schema ?? Schema, slot, value, null));

    private static Node Encode(DefinitionSchema schema, Type slot, object? value, string? name)
    {
        schema.CheckValue(slot, value);
        if (value is null)
            return new Literal("null");
        slot = Nullable.GetUnderlyingType(slot) ?? slot;
        var type = value.GetType();
        switch (value)
        {
            case string text: return new Literal(Quote(text));
            case int number: return new Literal(number.ToString(CultureInfo.InvariantCulture));
            case long number: return new Literal(number.ToString(CultureInfo.InvariantCulture));
            case bool flag: return new Literal(flag ? "true" : "false");
            case Guid: return new Literal(Quote("DefendingPlayer"));
            case Enum symbol: return EncodeEnum(type, symbol);
        }

        if (DefinitionValues.Components(type) is { } components)
        {
            if (DefinitionValues.Items(type, value) is not { } items)
                return new Literal(Quote(DefaultArray));
            var cells = new Cell[items.Length];
            for (var i = 0; i < cells.Length; i++)
            {
                var itemSlot = components.Length == 1 ? components[0] : components[i];
                var item = items[i] ?? throw DefinitionSchema.Error(type, $"null at index {i}; collection items need a value");
                cells[i] = new(null, Encode(schema, itemSlot, item, name));
            }
            return new Group('[', cells);
        }

        var shape = schema.Get(type);
        var parts = shape.TakeApart(value);
        if (shape.Scalar is { } scalar && schema.ScalarType(slot, scalar.Type) == type)
            return Encode(schema, scalar.Type, parts[0], name);

        var defaults = shape.Defaults(parts);
        var members = new List<Cell>();
        for (var i = 0; i < parts.Length; i++)
        {
            var member = shape.Members[i];
            var part = parts[i];
            if (member.UsesCardName && name is not null && Equals(part, name)
                || defaults.TryGetValue(member.Name, out var own) && Equals(part, own))
                continue;
            if (part is null && !member.AllowsNull)
                throw DefinitionSchema.Error(type, $"{member.TextName} needs a value");
            members.Add(new(member.TextName, Encode(schema, member.Type, part, name)));
        }

        var tag = new Literal(Quote(DefinitionSchema.Tag(slot, type)));
        if (members.Count == 0 && schema.ScalarType(slot, typeof(string)) is null)
            return tag;
        if (slot != type)
            members.Insert(0, new(TagMember, tag));
        return new Group('{', members);
    }

    private static Node EncodeEnum(Type type, Enum value)
    {
        if (Enum.GetName(type, value) is { } name)
            return new Literal(Quote(name));
        var flags = type.IsDefined(typeof(FlagsAttribute), false);
        if (flags && value.ToString("D") == "0")
            return new Group('[', []);
        var parts = Enum.Format(type, value, "F").Split(", ", StringSplitOptions.None);
        if (!flags || parts.Any(part => !Enum.IsDefined(type, part)))
            throw DefinitionSchema.Error(type, $"'{value}' contains an unnamed enum value");
        return new Group('[', parts.Select(part => new Cell(null, new Literal(Quote(part)))).ToArray());
    }

    private static byte[] Render(Node node)
    {
        var text = new StringBuilder();
        node.Render(text, 0, 0, 0);
        text.Append('\n');
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetBytes(text.ToString());
    }

    // Escape the JSON delimiters and control characters; leave printable Unicode in UTF-8.
    private static string Quote(string value)
    {
        var result = new StringBuilder(value.Length + 2).Append('"');
        foreach (var ch in value)
        {
            if (ch >= ' ' && ch is not ('"' or '\\'))
            {
                result.Append(ch);
                continue;
            }
            result.Append(ch switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                '\b' => "\\b",
                '\f' => "\\f",
                _ => "\\u" + ((int)ch).ToString("x4", CultureInfo.InvariantCulture),
            });
        }
        return result.Append('"').ToString();
    }

    private abstract record Node(int Width)
    {
        /// <summary>A value without a record in it: several of these share a line.</summary>
        internal abstract bool IsFlat { get; }
        internal abstract void Render(StringBuilder text, int indent, int column, int reserve);
    }

    private sealed record Literal(string Text) : Node(Text.Length)
    {
        internal override bool IsFlat => true;
        internal override void Render(StringBuilder text, int indent, int column, int reserve) => text.Append(Text);
    }

    // Member names come from the schema or envelope, and are always JSON-safe identifiers.
    private sealed record Cell(string? Name, Node Value)
    {
        internal int PrefixWidth => Name is null ? 0 : Name.Length + 4;
        internal void Render(StringBuilder text, int indent, int column, int reserve)
        {
            if (Name is not null)
                text.Append('"').Append(Name).Append("\": ");
            Value.Render(text, indent, column + PrefixWidth, reserve);
        }
    }

    private sealed record Group(char Open, IReadOnlyList<Cell> Cells)
        : Node(2 + Cells.Sum(cell => cell.PrefixWidth + cell.Value.Width) + Math.Max(0, Cells.Count - 1) * 2)
    {
        private const int Columns = 110;

        internal override bool IsFlat => Open == '[' && Cells.All(cell => cell.Value is Literal);

        internal override void Render(StringBuilder text, int indent, int column, int reserve)
        {
            var close = Open == '{' ? '}' : ']';
            var inline = Cells.Count == 0 || column + Width + reserve <= Columns;
            text.Append(Open);
            column++;

            // Keep a wrapper beside the collection it names, including the tag of a one-member variant.
            var tagged = Cells is [{ Name: TagMember }, { Value: Group }];
            var fold = tagged || Cells is [{ Value: Group }];
            if (!inline && fold)
            {
                var lead = tagged ? Cells[0].PrefixWidth + Cells[0].Value.Width + 2 : 0;
                var child = Cells[^1];
                if (column + lead + child.PrefixWidth + 1 <= Columns)
                {
                    if (tagged)
                    {
                        Cells[0].Render(text, indent, column, 0);
                        text.Append(", ");
                    }
                    child.Render(text, indent, column + lead, reserve + 1);
                    text.Append(close);
                    return;
                }
            }

            // Flat neighbours fill a line. Each record has lines of its own.
            for (var i = 0; i < Cells.Count; i++)
            {
                var cell = Cells[i];
                var last = i == Cells.Count - 1;
                var tail = last ? inline ? 1 + reserve : 0 : 1;
                var fills = i > 0 && cell.Value.IsFlat && Cells[i - 1].Value.IsFlat;
                if (i > 0)
                    text.Append(',');

                var tagFits = i == 0 && cell.Name == TagMember
                    && column + cell.PrefixWidth + cell.Value.Width + tail <= Columns;
                if (!inline && !tagFits && (!fills || column + 2 + cell.PrefixWidth + cell.Value.Width + tail > Columns))
                    text.Append('\n').Append(' ', column = indent + 2);
                else if (i > 0)
                {
                    text.Append(' ');
                    column += 2;
                }
                cell.Render(text, inline ? indent : indent + 2, column, tail);
                column += cell.PrefixWidth + cell.Value.Width;
            }
            if (!inline)
                text.Append('\n').Append(' ', indent);
            text.Append(close);
        }
    }
}
