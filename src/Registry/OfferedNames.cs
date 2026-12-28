using System.Globalization;
using Meitou.Lua;
using MoonSharp.Interpreter;

namespace MeitouChildrenOfKenshi;

/// <summary>What the host side of an offered name needs: where log lines go and which folder <c>io.open</c> may read now.</summary>
internal sealed record PreludeHost(Action<string> Line, Func<string?> ModFolder);

/// <summary>One name a race or family file may use: how the host installs it, or the Lua the prelude runs for it. A file that uses one
/// whose Registers is false does more than register, and its mod is left to the engine's Lua host (design/registry.md 8, condition 3;
/// decision V76 b).</summary>
internal sealed record OfferedName(string Name, Action<LuaSandbox, PreludeHost>? Install = null, string? Lua = null, bool Registers = false);

/// <summary>
/// The names a race or family file of another mod may use besides the two registry tables and the event functions, in this one
/// table (design/registry.md 2.4, lines 142-143) so that it can change: the player has been told of the list and has not answered.
/// Each behaves as the engine's own Lua host does (Meitou.Lua/KenshiLuaApi.cs PreludeLua, KenshiLuaBindings.cs
/// RegisterEnvironment), so a file runs here as it runs there.
/// </summary>
internal static class OfferedNames
{
    /// <summary>Of a file read through <c>io.open</c>.</summary>
    private const int MaxFileBytes = 256 * 1024;

    private static readonly System.Diagnostics.Stopwatch Uptime = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>In the order the prelude runs their Lua: a name that another one uses stands before it.</summary>
    internal static readonly IReadOnlyList<OfferedName> All =
    [
        new("unpack", Lua: "unpack = unpack or table.unpack", Registers: true),
        new("bit", Lua: "bit = bit or bit32", Registers: true),
        new("os.clock", (s, _) => s.Expose("os", "clock", _ => DynValue.NewNumber(Uptime.Elapsed.TotalSeconds))),
        new("os.date", (s, _) => s.Expose("os", "date", Date)),
        new("os.time", (s, _) => s.Expose("os", "time",
            _ => DynValue.NewNumber(DateTimeOffset.UtcNow.ToUnixTimeSeconds()))),
        new("os.execute", Lua: "os = os or {} os.execute = function() return nil, 'sandbox', 1 end"),
        new("io.open", (s, host) => s.Expose("", "__cok_read", a => ReadModFile(host.ModFolder(), a)), Lua: """
            local read_file = __cok_read
            __cok_read = nil
            io = io or {}
            io.open = function(path, mode)
              if mode ~= nil and mode ~= "r" and mode ~= "rb" then return nil, "read-only" end
              local content = read_file(tostring(path or ""))
              if content == nil then return nil, "not found" end
              local pos = 1
              local file = {}
              function file.read(_, fmt)
                if pos > #content then return nil end
                if fmt == "*a" or fmt == "a" then
                  local rest = content:sub(pos)
                  pos = #content + 1
                  return rest
                end
                local stop = content:find("\n", pos, true)
                local line = content:sub(pos, stop and stop - 1 or #content)
                pos = stop and stop + 1 or #content + 1
                return (line:gsub("\r$", ""))
              end
              function file.lines(self) return function() return self:read("*l") end end
              function file.close() return true end
              return file
            end
            """),
        new("lektor", Lua: """
            lektor = lektor or {}
            function lektor.new()
              local list = {}
              function list:push(v) self[#self + 1] = v end
              function list:size() return #self end
              return list
            end
            """),
        new("itemType", Lua: "itemType = itemType or { BUILDING = 1, CHARACTER = 2, WEAPON = 3, ARMOUR = 4, ITEM = 5, "
            + "ANIMAL_CHARACTER = 6, CONTAINER = 7, TOWN = 8, DOOR = 9, RACE = 10 }"),
        new("SpecialTypes", Lua: "SpecialTypes = SpecialTypes or { GATE = 1, DOOR = 2, WALL = 3, HOUSE = 4 }"),
        new("RobotLimbs", Lua: "RobotLimbs = RobotLimbs or { LEFT_ARM = 0, RIGHT_ARM = 1, LEFT_LEG = 2, RIGHT_LEG = 3 }"),
        new("LimbState",
            Lua: "LimbState = LimbState or { LIMB_ORIGINAL = 0, LIMB_STUMP = 1, LIMB_REPLACED = 2, LIMB_CRUSHED = 3 }"),
        new("WaterState", Lua: "WaterState = WaterState or { NO_WATER = 0, SHALLOW = 1, DEEP = 2 }"),
        new("GroundType", Lua: "GroundType = GroundType or { SAND = 0, GRASS = 1, MUD = 2, DIRT = 3, ROCK = 4 }"),
        new("BuildingClassType",
            Lua: "BuildingClassType = BuildingClassType or { NORMAL = 0, FARM = 1, WALL = 2, GATE = 3, HOUSE = 4 }"),
        new("json.encode", (s, _) => s.Expose("json", "encode",
            a => DynValue.NewString(a.Count > 0 ? PreludeJson.Encode(a[0]) : "null"))),
        new("json.decode", (s, _) => s.Expose("json", "decode",
            a => a.Count > 0 && a[0].Type == DataType.String ? PreludeJson.Decode(a[0].String) : DynValue.Nil)),
        new("KenshiLua.log", (s, host) => s.Expose("KenshiLua", "log", a =>
        {
            host.Line(a.Count > 0 ? a[0].ToPrintString() : "");
            return DynValue.Nil;
        }), Registers: true),
        // Offered since decision V76 b: in the engine both return fixed tables and touch no world (Meitou.Lua/KenshiLuaApi.cs,
        // PreludeLua), and they give here what the engine's own Lua machine gives. Both can mislead a script: the two limits are
        // always 20 and 30, and the save manager always answers "not loading" and the save name "meitou".
        new("getGlobalConstants", Lua: "function getGlobalConstants() return { MAX_SQUAD_SIZE = 20, MAX_FACTION_SIZE = 30 } end"),
        new("SaveManager", Lua: """
            SaveManager = {
              getSingleton = function()
                return {
                  isLoading = function() return false end,
                  isLoadingFromASaveGame = function() return false end,
                  getCurrentSaveName = function() return "meitou" end,
                }
              end
            }
            """),
        new("KenshiLua.version", Lua: "KenshiLua.version = '1.0.0-meitou'"),
        new("KenshiLua.isMeitou", Lua: "KenshiLua.isMeitou = true"),
    ];

    /// <summary>The Lua that takes every name that counts as more out of the globals and out of <c>KenshiLua</c>, into the prelude's own
    /// tables <c>more</c> and <c>more_kl</c>, from which the notes give it to a file that reads it. A library goes as a whole.</summary>
    internal static string Withheld { get; } = string.Join("\n", All.Where(n => !n.Registers)
        .Select(n => n.Name.Split('.') is ["KenshiLua", { } field]
            ? $"more_kl.{field}, KenshiLua.{field} = KenshiLua.{field}, nil"
            : $"more.{n.Name.Split('.')[0]}, {n.Name.Split('.')[0]} = {n.Name.Split('.')[0]}, nil")
        .Distinct());

    /// <summary><c>os.date(fmt)</c>: the local time with the <c>%Y %m %d %H %M %S</c> fields filled in.</summary>
    private static DynValue Date(CallbackArguments a)
    {
        string format = a.Count > 0 && a[0].Type == DataType.String ? a[0].String : "%Y-%m-%d %H:%M:%S";
        DateTime now = DateTime.Now;
        CultureInfo culture = CultureInfo.CurrentCulture;

        return DynValue.NewString(format
            .Replace("%Y", now.ToString("yyyy", culture))
            .Replace("%m", now.ToString("MM", culture))
            .Replace("%d", now.ToString("dd", culture))
            .Replace("%H", now.ToString("HH", culture))
            .Replace("%M", now.ToString("mm", culture))
            .Replace("%S", now.ToString("ss", culture)));
    }

    /// <summary>A text file inside the folder of the mod whose file is being evaluated; nil when it is missing, too big or outside.
    /// A path that begins with the folder is taken from the folder; failing that, its leaf name is tried, as the engine does.</summary>
    private static DynValue ReadModFile(string? folder, CallbackArguments a)
    {
        if (string.IsNullOrEmpty(folder) || a.Count < 1 || a[0].Type != DataType.String) return DynValue.Nil;

        string request = a[0].String.Trim().Replace('\\', '/');
        string root = folder.TrimEnd('\\', '/').Replace('\\', '/') + "/";
        if (request.StartsWith(root, StringComparison.OrdinalIgnoreCase)) request = request[root.Length..];

        string leaf = Path.GetFileName(request);
        string? full = LuaSandbox.SafePath(folder, request)
            ?? (leaf.Length > 0 ? LuaSandbox.SafePath(folder, leaf) : null);
        if (full is null) return DynValue.Nil;

        try
        {
            var file = new FileInfo(full);
            if (!file.Exists || file.Length > MaxFileBytes) return DynValue.Nil;

            return DynValue.NewString(File.ReadAllText(full));
        }
        catch (Exception)
        {
            // An unreadable file reads as missing.
            return DynValue.Nil;
        }
    }
}
