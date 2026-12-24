using System.Globalization;

namespace MeitouChildrenOfKenshi;

// What a submission looks like once it has left Lua (design/registry.md 2.7). A value is null, bool, double, string, RawTable or
// RawOther. The validators see only these, never a type of the Lua library.

/// <summary>A value of a type that carries nothing here: <c>function</c>, <c>userdata</c> or <c>thread</c>.</summary>
public sealed record RawOther(string TypeName);

public sealed class RawTable
{
    private readonly List<KeyValuePair<object, object?>> _pairs = [];
    private readonly Dictionary<object, object?> _byKey = [];

    /// <summary>In the order the Lua library walks the table; nil values left out.</summary>
    public IReadOnlyList<KeyValuePair<object, object?>> Pairs => _pairs;

    /// <summary>Null when missing.</summary>
    public object? Get(string key) => _byKey.GetValueOrDefault(key);

    /// <summary>The value under the number key; null when missing.</summary>
    public object? At(int position) => _byKey.GetValueOrDefault((double)position);

    internal void Add(object key, object value)
    {
        _pairs.Add(new(key, value));
        _byKey[key] = value;
    }
}

public sealed record RawSubmission(long Position, FileOrigin Origin, object? Value);

/// <summary>How the originals read a plain value.</summary>
internal static class Raw
{
    /// <summary>The string, if the value is a string and not empty; else null. A number is not text.</summary>
    internal static string? Text(object? v) => v is string { Length: > 0 } s ? s : null;

    /// <summary>The number, if the value is a finite number; else null. The text "80" is not a number.</summary>
    internal static double? Number(object? v) => v is double d && double.IsFinite(d) ? d : null;

    /// <summary>The values at 1, 2, 3 ... up to the first empty position.</summary>
    internal static List<object> List(object? v)
    {
        var values = new List<object>();
        if (v is RawTable table)
        {
            for (int i = 1; table.At(i) is { } value; i++) values.Add(value);
        }

        return values;
    }

    /// <summary>Anything but nil and false.</summary>
    internal static bool Truthy(object? v) => v is not null and not false;

    /// <summary>Lua's <c>tostring</c>, for log lines; a table or function is its type name alone.</summary>
    internal static string Show(object? v) => v switch
    {
        null => "nil",
        bool b => b ? "true" : "false",
        string s => s,
        double d => Show(d),
        RawTable => "table",
        RawOther other => other.TypeName,
        _ => v.GetType().Name,
    };

    internal static string Show(double d)
    {
        if (double.IsPositiveInfinity(d)) return "inf";
        if (double.IsNegativeInfinity(d)) return "-inf";
        if (double.IsNaN(d)) return "nan";

        return d.ToString("G14", CultureInfo.InvariantCulture).Replace("E", "e", StringComparison.Ordinal);
    }
}
