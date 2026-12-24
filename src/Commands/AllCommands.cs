namespace MeitouChildrenOfKenshi;

/// <summary>
/// Every command of the mod goes into the table here, once, in the order <c>cok-help</c> shows. <c>Mod.Initialize</c> calls it and
/// gives each verb to the engine's console; the offline program calls it and drives the table itself.
/// </summary>
internal static class AllCommands
{
    internal static void Add(CokHost host)
    {
        CommandTable table = host.Commands;
        TestCommands.Add(table);
        host.Golden.AddCommand(table);
        StateCommands.Add(table);
        LookCommands.Add(table);
        host.Golden.Add("skin", needsWorld: false, static (_, _) => FaceCurves.Table());
        InterfaceCommands.Add(table);
        RaceCommands.Add(host);
        DataCommands.Add(table);
        GrowthCommands.Add(table);
        LimbCommands.Add(table);
        ContentCommands.Add(table);
        RecordedSets.Add(host);
    }
}
