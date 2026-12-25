# Children of Kenshi for Meitou: the source

The code of the mod Children of Kenshi for [Meitou](https://github.com/VlcekM/MeitouClient): children in your squad grow up, day by day, until they
are adults at 18. It is a rewrite of Children of Kenshi and Children of Kenshi: Bloodlines by Meloo (Mel182), made with the author's permission.

**This is an early version, for players who want to help test it.** It has the children, not yet the families: no pregnancy, birth or babies, and no family
panel.

## To play

1. You need Kenshi and [Meitou](https://github.com/VlcekM/MeitouClient) 0.47.1 or later. The mod does nothing in Kenshi without Meitou.
2. Make a copy of your save.
3. Download `MeitouChildrenOfKenshi-0.1.1.zip` from the [Releases](../../releases) page (not "Source code") and unzip it into the `mods` folder of Kenshi, so that
   `mods/MeitouChildrenOfKenshi/meitou.json` exists.
4. Enable it in the launcher, and switch the two original mods off: Children of Kenshi, and Children of Kenshi: Bloodlines.
5. In a new game, save once and load that save before you play on. Meitou 0.47.1 otherwise loses the progress of the Natsuko quest.

## What to look at, and how to report it

- Children in your squad over some days: height, face, hair, clothes that do not fit.
- Children you meet in towns, before and after they join you, and after you save and load.
- The Natsuko quest to its end. After the recruiter accepts he may walk off: go after him with everybody, and he asks for the names. Does he?
- Whether the game stutters in towns with many children.

Open an [issue](../../issues) with what you did, what you saw, your Meitou version, your other mods, and if you can a picture and the save.

## Building

This repository holds only the code. The models, textures, data and race files come from the original mods and are not in it, so what you build from it is not a
playable mod by itself; the zip under Releases is.

You need the .NET 11 SDK and Meitou 0.47.1. Set `MEITOU_GAME_DIR` to the Meitou folder that has `MeitouClient.dll` in it, then:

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

## Licence

GNU General Public License, version 3 or later: see `LICENSE`. It covers the code here, not the files of the original mods.
