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
        host.Odds.AddCommand(table);
        SliderMix.AddOdds(host.Odds);
        FaceRule.AddOdds(host.Odds);
        EyeRule.AddOdds(host.Odds);
        Conception.AddOdds(host.Odds);
        Birth.AddOdds(host.Odds);
        SquadCommands.Add(table);
        TestFurniture.Add(table);
        CarryCommands.Add(table);
        DangerCommands.Add(table);
        StateCommands.Add(table);
        LookCommands.Add(table);
        LookSets.Add(host);
        host.Golden.Add("skin", needsWorld: false, static (_, _) => FaceCurves.Table());
        InterfaceCommands.Add(table);
        EditorCommands.Add(table);
        RaceCommands.Add(host);
        DataCommands.Add(table);
        GrowthCommands.Add(table);
        LimbCommands.Add(table);
        BirthCommands.Add(table);
        HoldCommands.Add(table);
        HungerCommands.Add(table);
        InheritanceCommands.Add(table);
        JoiningCommands.Add(table);
        FamilyCommands.Add(table);
        ConceptionCommands.Add(host);
        ContentCommands.Add(table);
        NpcCommands.Add(host);
        RecordedSets.Add(host);
        InheritedSets.Add(host);
        HoldSets.Add(host);
    }
}
