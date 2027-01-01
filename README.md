# Children of Kenshi for Meitou: the source

The code of the mod Children of Kenshi for [Meitou](https://github.com/VlcekM/MeitouClient): couples in your squad can have children, and children grow up,
day by day, until they are adults at 18. If you switch it on, they grow old as well. It is a rewrite of Children of Kenshi and Children of Kenshi: Bloodlines by Meloo (Mel182), made with the author's permission.

**This is a beta (1.2.1), for players who want to help test it.** Families, babies, growing up and, if you switch it on, growing old are all in it.

## To play

1. You need Kenshi and [Meitou](https://github.com/VlcekM/MeitouClient) 0.49.1 or later. Do not switch the mod on in Kenshi without Meitou: it does not work there.
2. Make a copy of your save.
3. Download `MeitouChildrenOfKenshi-1.2.1-beta.zip` from the [Releases](../../releases) page (not "Source code") and unzip it into the `mods` folder of Kenshi, so that
   `mods/MeitouChildrenOfKenshi/meitou.json` exists. If you have an earlier version there, delete that folder first.
4. Enable it in the launcher, and switch the two original mods off: Children of Kenshi, and Children of Kenshi: Bloodlines. Switch Meitou Bloodlines Patch off too, if you have it.
   It runs beside Repopulate The Wasteland: each mod keeps its own pregnancies and children, a child of either is never given a child,
   and a woman pregnant by one does not conceive by the other.
   If you have a save already, do not press Continue the first time: it starts the game with the mods the save was made with. Click Main menu beside it and load your save there.
5. On Meitou 0.49.1 only: in a new game, save once and load that save before you play on. That version otherwise loses the progress of the Natsuko quest.

## What to look at, and how to report it

- A family from the couple to the grown child: conceiving, the pregnancy, the birth, feeding and carrying the baby, the day it joins.
- Children in your squad over some days: height, face, hair, clothes that do not fit. Do they take after their parents?
- Your squad with children when enemies come: do the small ones run, do the older ones stay and fight, and whom do the enemies go after?
- How much small children can take in a fight, and whether their feet stay on the ground when they run.
- Growing old, with "Aging and natural death" switched on in the settings: how your people look over the years, in clothes and armour too, whether training wins back what they lose, and what they die of.
- A mother who leaves your squad and comes back, and children you have met and meet again later.
- Children you meet in towns, before and after they join you, and after you save and load.
- The Natsuko quest to its end, in a new game or after "Import game...": in a save made without this mod or the originals, towns you have already visited get none of its people. After the recruiter accepts he may walk off: go after him with everybody, and he asks for the names. Does he?
- Old Wreckage, the hidden outpost of that quest: are its houses locked, and is there loot in the chests? Its people open some of the doors soon; that is no fault.
- Whether the game stutters in towns with many children.

Not tested: multiplayer. Children's faces may look wrong for players who join.

The settings and messages come in English and eight more languages. Those eight are machine-made and no speaker has checked them: corrections are welcome.

Open an [issue](../../issues) with what you did, what you saw, your Meitou version, your other mods, and if you can a picture and the save.

## Building

This repository holds only the code. The models, textures, data and race files come from the original mods and are not in it, so what you build from it is not a
playable mod by itself; the zip under Releases is.

You need the .NET 11 SDK and Meitou 0.49.1 or later. Set `MEITOU_GAME_DIR` to the Meitou folder that has `MeitouClient.dll` in it, then:

    dotnet build src/MeitouChildrenOfKenshi.csproj -c Release

The result is `src/bin/Release/net11.0/MeitouChildrenOfKenshi.dll`.

Comments in the code cite design notes (`design/...`, `spec/...`, "answer 100") that are not published.

## Credits

- **Meloo (Mel182)**: [Children of Kenshi](https://steamcommunity.com/sharedfiles/filedetails/?id=3792417331) and
  [Children of Kenshi: Bloodlines](https://steamcommunity.com/sharedfiles/filedetails/?id=3817478988), the originals this is built on
- **Lawh**: [Children](https://steamcommunity.com/sharedfiles/filedetails/?id=1688594162)
- **DaMagicMan**: [Children Overhaul](https://steamcommunity.com/sharedfiles/filedetails/?id=3253031763)
- **OMOCHI**: [Patchwork Armour](https://steamcommunity.com/sharedfiles/filedetails/?id=1331619007)
- **FЁdor**: [Fixed female mesh](https://steamcommunity.com/sharedfiles/filedetails/?id=3170886213), whose corrected joints the human girls' mesh has
- [Happy Families (Natural Childbirth)](https://steamcommunity.com/sharedfiles/filedetails/?id=3800064617): an inspiration, named by the originals' page for how their children grow
- The faces of the small children are made after the average faces of two studies: [Bruggink and others 2022](https://doi.org/10.7717/peerj.13281) (CC BY 4.0) and
  [Matthews and others 2021](https://doi.org/10.1038/s41598-021-91465-z) ([data](https://github.com/harrymatthews50/3DGrowthCurves), GPL-3.0). No scan is in the mod; `THIRD_PARTY_NOTICES.md` says what was made from them

## Licence

GNU General Public License, version 3 or later: see `LICENSE`. It covers the code here, not the files of the original mods.
