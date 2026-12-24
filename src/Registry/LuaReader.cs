using MoonSharp.Interpreter;

namespace MeitouChildrenOfKenshi;

/// <summary>Copies the submissions out of Lua, after the last file; the sandbox can then be dropped.</summary>
internal static class LuaReader
{
    /// <summary>
    /// Every positive whole-number position, ascending, so a gap hides nothing. The copy works from a list rather than by recursion and
    /// copies each table once, so a table that holds itself or is nested very deep does no harm. No Lua code runs, so a metatable is
    /// not asked.
    /// </summary>
    internal static List<RawSubmission> Read(Table submissions, IReadOnlyDictionary<long, FileOrigin> origins)
    {
        var copies = new Dictionary<Table, RawTable>(ReferenceEqualityComparer.Instance);
        var toFill = new Queue<(Table From, RawTable To)>();

        object? Copy(DynValue value)
        {
            switch (value.Type)
            {
                case DataType.Nil or DataType.Void: return null;
                case DataType.Boolean: return value.Boolean;
                case DataType.Number: return value.Number;
                case DataType.String: return value.String;
                case DataType.Table:
                    if (!copies.TryGetValue(value.Table, out RawTable? copy))
                    {
                        copies[value.Table] = copy = new RawTable();
                        toFill.Enqueue((value.Table, copy));
                    }
                    return copy;
                case DataType.Function or DataType.ClrFunction: return new RawOther("function");
                case DataType.Thread: return new RawOther("thread");
                default: return new RawOther("userdata");
            }
        }

        List<RawSubmission> read = [.. origins
            .OrderBy(o => o.Key)
            .Select(o => new RawSubmission(o.Key, o.Value, Copy(submissions.Get((double)o.Key))))];

        while (toFill.TryDequeue(out var next))
        {
            foreach (TablePair pair in next.From.Pairs)
            {
                if (Copy(pair.Key) is { } key && Copy(pair.Value) is { } value) next.To.Add(key, value);
            }
        }

        return read;
    }
}
