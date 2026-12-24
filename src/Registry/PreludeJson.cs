using System.Globalization;
using System.Text;
using System.Text.Json;
using MoonSharp.Interpreter;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// <c>json.encode</c> and <c>json.decode</c> for race and family files, with the behaviour of the engine's own (Meitou.Lua/LuaJson.cs,
/// which is internal): twelve levels deep at most, and whatever cannot be mapped becomes null or nil without an error.
/// Choice: written here rather than reached by reflection, so that an engine update cannot break it.
/// </summary>
internal static class PreludeJson
{
    private const int MaxDepth = 12;
    private const int MaxTextLength = 256 * 1024;

    internal static string Encode(DynValue value)
    {
        var text = new StringBuilder();
        Write(text, value, 0);

        return text.ToString();
    }

    /// <summary>Nil for blank or over-long text and for malformed JSON.</summary>
    internal static DynValue Decode(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxTextLength) return DynValue.Nil;

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return Read(document.RootElement, 0);
        }
        catch (Exception)
        {
            return DynValue.Nil;
        }
    }

    private static void Write(StringBuilder text, DynValue value, int depth)
    {
        if (depth > MaxDepth) text.Append("null");
        else if (value.Type == DataType.Boolean) text.Append(value.Boolean ? "true" : "false");
        else if (value.Type == DataType.Number && double.IsFinite(value.Number))
            text.Append(value.Number.ToString("G17", CultureInfo.InvariantCulture));
        else if (value.Type == DataType.String) text.Append(JsonSerializer.Serialize(value.String));
        else if (value.Type == DataType.Table) WriteTable(text, value.Table, depth + 1);
        else text.Append("null");
    }

    /// <summary>An array when the keys are exactly 1..n, otherwise an object of the string and number keys.</summary>
    private static void WriteTable(StringBuilder text, Table table, int depth)
    {
        int length = table.Length;
        bool array = length > 0 && table.Pairs.All(p => p.Key.Type == DataType.Number
            && p.Key.Number >= 1 && p.Key.Number <= length && Math.Floor(p.Key.Number) == p.Key.Number);

        if (array)
        {
            text.Append('[');
            for (int i = 1; i <= length; i++)
            {
                if (i > 1) text.Append(',');
                Write(text, table.Get(i), depth);
            }
            text.Append(']');
            return;
        }

        text.Append('{');
        bool first = true;
        foreach (TablePair pair in table.Pairs)
        {
            if (pair.Key.Type is not (DataType.String or DataType.Number)) continue;

            if (!first) text.Append(',');
            first = false;

            string name = pair.Key.Type == DataType.String ? pair.Key.String : pair.Key.Number.ToString(CultureInfo.InvariantCulture);
            text.Append(JsonSerializer.Serialize(name)).Append(':');
            Write(text, pair.Value, depth);
        }
        text.Append('}');
    }

    /// <summary>The tables are made without an owning script, which any script may then hold.</summary>
    private static DynValue Read(JsonElement element, int depth)
    {
        if (depth > MaxDepth) return DynValue.Nil;

        switch (element.ValueKind)
        {
            case JsonValueKind.True: return DynValue.True;
            case JsonValueKind.False: return DynValue.False;
            case JsonValueKind.Number: return DynValue.NewNumber(element.GetDouble());
            case JsonValueKind.String: return DynValue.NewString(element.GetString() ?? "");

            case JsonValueKind.Array:
                var list = new Table(null);
                int position = 1;
                foreach (JsonElement item in element.EnumerateArray()) list.Set(position++, Read(item, depth + 1));
                return DynValue.NewTable(list);

            case JsonValueKind.Object:
                var map = new Table(null);
                foreach (JsonProperty property in element.EnumerateObject()) map.Set(property.Name, Read(property.Value, depth + 1));
                return DynValue.NewTable(map);

            default: return DynValue.Nil;
        }
    }
}
