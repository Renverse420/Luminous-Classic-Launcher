# Luminous & Classic Launcher

A PC launcher for two Mario Kart Wii packs: **Luminous Redux** and **CTGP Classic**.

## Features

### One switch for both packs

The two pictures at the top of the sidebar switch between Luminous Redux and CTGP Classic from every page; each has its own Install, Update and Play. The whole launcher takes on the look of the pack that is chosen: a moonlit mountain night for Luminous Redux, the black and orange of its Wii loader for CTGP Classic.

| Luminous Redux | CTGP Classic |
| :---: | :---: |
| ![Luminous Redux](docs/images/1.14.0/home-luminous.jpg) | ![CTGP Classic](docs/images/1.14.0/home-classic.jpg) |

### Install and update

Packs come from the releases of [Luminous-Classic-Releases](https://github.com/Renverse420/Luminous-Classic-Releases). Updates use the small zips ("Mini", or from one version to another) when a chain of them reaches the newest version, and the full zip otherwise. Every download is checked against GitHub's SHA-256.

| An update on its way | Settings > Packs |
| :---: | :---: |
| ![An update on its way](docs/images/1.7.0/update.jpg) | ![Settings > Packs](docs/images/packs-dlss-3.jpg) |

### Changelog

What changed in every version of the chosen pack, from the sidebar or from *What's new* on Home. It is the same list as the game's own Changelog. CTGP Classic's track updates are in it with their version and date. Versions that are out but not installed yet are marked, so you can read what an update brings before you take it; this works without the pack, too.

| What changed in every version | An update's changes, before you take it |
| :---: | :---: |
| ![What changed in every version](docs/images/1.14.0/changelog.jpg) | ![An update's changes, before you take it](docs/images/1.14.0/changelog-new.jpg) |

### Your files stay yours

Saves (`Riivolution/save`), Riivolution's settings, the pack's `My Stuff` folder and the Wii launcher's settings are never overwritten or removed by an install, update or removal.

### Save choice

Up to Beta 174 and v5 Beta 62 each pack's Riivolution XML had four choices (own save, OptPack's, CTGP-R Classic's, Luminous's); with those betas one can be picked in Settings > Packs, and the profile pages read the save it uses. Newer betas only have the first, On. Whoever picked another one gets On with them; the other saves stay in `Riivolution/save`.

### Mods

The Mods page finds mods on [GameBanana](https://gamebanana.com/games/5896), says before the download what of each the packs can use, and adds it with one click. Archives (zip, 7z, rar), folders and single files from your computer work too, also dropped onto the page. Each pack has its own switches, the upper of two mods goes first where they replace the same file, and a mod with several versions asks which one to use.

Everything goes through the pack's `My Stuff` folder: the pack itself stays as it is, files you put there yourself always go before the mods, and the launcher offers to turn on the game's My Stuff setting. My Stuff can only replace whole files of the game, so tracks and mods for other packs' extra characters can't be used and aren't listed.

| Your mods | Mods on GameBanana |
| :---: | :---: |
| ![Your mods](docs/images/1.7.0/mods.jpg) | ![Mods on GameBanana](docs/images/1.7.0/mods-online.jpg) |

### Wii and Wii U

"Copy to SD card" puts the installed pack and its Wii launcher (and, if wanted, the Wii Menu channel WADs) on an SD card. It copies only what changed and leaves the card's saves, My Stuff and the console's own downloaded updates alone.

### Native version (experimental)

On Windows and macOS, Home's **Dolphin | Native PC** switch (**Native Mac** on a Mac; also in Settings > Packs) builds the pack into a program of its own with patchzyy's [WiiCompiled](https://github.com/patchzyy/Wiicompiled) (in [a version made for the packs](https://github.com/Renverse420/Wiicompiled)), and Play then starts it without Dolphin. The mouse works in its menus with any controller, and you can type names and numbers on your computer's keyboard. It can show as many pictures a second as your monitor does, and on Windows with an NVIDIA RTX card it can use NVIDIA DLSS. See [below](#native-version-wiicompiled).

| Luminous Redux as a Windows program | CTGP Classic as a Windows program |
| :---: | :---: |
| ![Luminous Redux as a Windows program](docs/images/native-luminous.jpg) | ![CTGP Classic as a Windows program](docs/images/native-classic.jpg) |

### Rooms

Retro WFC rooms with a "Luminous & Classic" filter, every Retro WFC room, and the packs' Direct Connection worldwide rooms from the room server.

| Luminous & Classic rooms on Retro WFC | Direct Connection worldwides |
| :---: | :---: |
| ![Luminous & Classic rooms on Retro WFC](docs/images/1.7.0/rooms.jpg) | ![Direct Connection worldwides](docs/images/1.7.0/rooms-direct.jpg) |

| Who is in a room | Your friends and where they play |
| :---: | :---: |
| ![Who is in a room](docs/images/1.7.0/room-details.jpg) | ![Your friends and where they play](docs/images/1.7.0/friends.jpg) |

### The game's symbols in names

A Mii's name can have any of the game's own 130 symbols: buttons, faces, stars, wheels, trophies, and the players' lights in all five colors. They are in the window that renames a license's Mii (My profiles > Rename) and in the Mii editor under Info, behind the face next to Mii Name. In the rooms, the friends list and My Miis, names with symbols look nearly the way the game shows them.

![The game's symbols](docs/images/game-symbols.jpg)

### Everything else from Wheel Wizard

Dolphin set-up (or a managed Dolphin), the Mii editor, licenses, friends.

| Licenses | Miis |
| :---: | :---: |
| ![Licenses](docs/images/1.7.0/profile.jpg) | ![Miis](docs/images/1.7.0/miis.jpg) |

### Installed or portable

The first start asks whether to install the launcher or keep everything in one folder, then which pack to start with. Settings > Launcher can change it later.

| The first start | Pick a pack |
| :---: | :---: |
| ![The first start](docs/images/first-start.jpg) | ![Pick a pack](docs/images/first-start-packs.jpg) |

*The players, friend codes, rooms and mods in these pictures are made up.*

Requirements: Windows 10/11, macOS 12 or newer, or Linux; Dolphin (the launcher can install it); and your own Mario Kart Wii disc image (PAL, NTSC-U, NTSC-J or NTSC-K).

## Installing on a Mac

1. Download the disk image from the [latest release](https://github.com/Renverse420/Luminous-Classic-Launcher/releases/latest): `LuminousClassicLauncher_macOS_arm64.dmg` for Apple silicon (M1 and newer) or `LuminousClassicLauncher_macOS_Intel.dmg` for Intel. Apple menu > About This Mac tells you which chip your Mac has.
2. Open it and drag the launcher to Applications.
3. Open the launcher there. The app isn't registered with Apple, which takes a paid developer account, so macOS blocks it. Press **Done**, not Move to Trash.
4. Open System Settings > Privacy & Security, scroll down and press **Open Anyway**. macOS asks once more: press **Open Anyway** again (the highlighted button is Move to Trash), then enter your password. (macOS 12: System Preferences > Security & Privacy > General.)

That is needed once. Later versions are installed by the launcher itself.

## Based on Wheel Wizard

This launcher is a modified version of [Wheel Wizard](https://github.com/TeamWheelWizard/WheelWizard) by Patchzy and WantToBeeMe (with contributions from Ruben, Lasagna, Matellush, Jamie and the translators managed by Eppe), licensed under the GNU General Public License v3.0. It is not made or endorsed by Team Wheel Wizard. What was changed:

- Its distribution and its PC port are taken out; Luminous Redux and CTGP Classic are installed instead (`WheelWizard/Features/CustomDistributions/Packs`, `PackDistribution.cs`, `SdCardInstaller.cs`).
- Its mod manager is replaced by one for the packs' My Stuff folder (`Features/Mods`).
- Its leaderboards, badges, crash-report uploads and its own online services are taken out.
- It has a look of its own, one for each pack (`WheelWizard/Views/Themes`, `PackAppearance`, `WheelWizard/Resources/Packs`).
- The first start asks whether to install it or to make it portable (`Features/ApplicationData/Placement`). Installed, the program and its data (`Data`) go into a folder of your choice, by default `%LOCALAPPDATA%\Programs\LuminousClassicLauncher`, with a Start menu shortcut. Portable, everything stays in one folder with the file `portable-lcl.txt` in it, and that folder can be moved. Settings > Launcher can make it portable later, or install a portable one. On Windows an installed launcher is in the list of installed apps; uninstalling keeps the packs and saves unless you tick their box. On a Mac the app goes to Applications and its data to `~/Library/Application Support/LuminousClassicLauncher`. It never touches an installed Wheel Wizard.
- The macOS version has its own app, disk image and self-update (`macos`, `MacUpdatePlatform.cs`).

The C# namespaces are still `WheelWizard.*`, so fixes from upstream stay easy to bring over.

## Native version (WiiCompiled)

WiiCompiled by patchzyy (GPL-3.0) translates Mario Kart Wii's PowerPC code into C++ and compiles it, on the player's own computer from their own disc. The launcher uses a fork of it, [Renverse420/Wiicompiled](https://github.com/Renverse420/Wiicompiled), which has what the packs need and what is new in their native version. Its README says what is different there, and its commits show each step. (Launchers 1.0 to 1.11 downloaded patchzyy's releases and changed the source code on the player's computer.)

1. It downloads the fork's setup (`WiiCompiled-Setup.exe` or `WiiCompiled-Setup-macos.run` of the pinned release, checked against its SHA-256) and unpacks the payload glued to it: the translator, CMake, Ninja, nodtool and the build workspace, on Windows also the LLVM compiler. A Mac compiles with Apple's Command Line Tools; without them the launcher offers to open Apple's installer. The launcher has none of WiiCompiled's source code and no longer changes it, and no other mod is downloaded.
2. It extracts the game from the disc image set in the launcher (unmodified PAL, NTSC-U, NTSC-J or NTSC-K).
3. It adds a profile per installed pack to WiiCompiled's project for that disc (the pack's `CodeR.pul`, its Riivolution XML and save choice; the mod profile WiiCompiled ships with is switched off), translates the game and the pack's code, and compiles the program (`Features/Native`). The Windows setup ships its libraries precompiled; on a Mac the first build of each pack downloads their source code from their projects, at the versions WiiCompiled pins, and compiles them too.
   - The pack's code is taken as it is: Retro WFC lets a pack in by the hash of its code, and the program reports the hash of the code it was made from. The packs' Deflicker setting has no effect in the native version.
   - Retro WFC's login code is built in. On a console the pack downloads it at every login and runs it, which a program translated beforehand can't do. The launcher downloads it from the same server, checks the server's signature as the consoles do (`RetroWfcLogin.cs`), and WiiCompiled's translator turns it into a part of the program. Play asks the server whether it is still the same (at most every 10 minutes) and builds again when it isn't. When the server can't be reached for the first build, everything but Retro WFC works, and the next Play with a connection adds it.
4. The program goes to `Native\<Pack>` in the launcher's data folder, with WiiCompiled's portable settings pointing at the disc's files and the installed pack. Saves are the pack's own (`riivolution/save`), the same files Dolphin uses. The native programs have a NAND of their own (the packs' settings and VR are in it). Their Miis are the same as Dolphin's (`NativeMiis.cs`): what the packs' Mii Creator makes or changes in the native version goes into Dolphin's list, and the native version gets that list at every start. No Mii is lost on the way: a list that is full, damaged or in use stays as it is, and Dolphin's list from before is kept beside it as `RFL_DB.dat.bak`. On a Mac it is an app with the pack's name and icon. In the game, F10 (Fn+F10 on most Macs) opens WiiCompiled's settings: graphics, sound, and which controller (or the keyboard) each player uses; without a controller, pick the keyboard there first.

On a Mac, macOS asks once for each pack whether it may find devices on your local network. Click **Allow**: without it, Direct Connection rooms with another computer in your home are not found. You can change it later in System Settings > Privacy & Security > Local Network.

A build takes a few minutes the first time and about a minute after a pack update; Play rebuilds when the installed beta, the save choice, the game file or Retro WFC's login code changed, or when a new launcher version builds it better. When that last one is the only reason, the game that was built before still plays: Play asks before it downloads a newer WiiCompiled, and "Play as it is" is remembered. If the build fails, or its download is cancelled, the old game stays. Everything takes about 6 GB for both packs. Online, the native version plays on Retro WFC and on Direct Connection, together with Dolphin and Wii players. What doesn't work there: the in-game updater (update with the launcher instead).

`LCL_WIICOMPILED_SETUP` points the launcher at a local copy of the setup (still checked against the SHA-256).

### Mouse and keyboard

- **The mouse works in the menus.** It moves the pointer that a Wii Remote has there (a hand in Luminous Redux, an arrow in CTGP Classic): the left button is A, the right one is B. It works with every controller, and that controller stays the one you play with. Whatever you used last has the selection. At the title with several controllers connected, and on the results after a race, press A on your controller. F10 > Controller settings (Fn+F10 on most Macs) has a switch for it.
- **You can type on your computer's keyboard** when the game asks for a name, a number, a friend code or a room code, again with every controller. There, Enter is OK and Escape is Back. For names and for the numbers in the settings and the room table the pack has to be Luminous Redux Beta 181 or CTGP Classic v5.0.0, or newer.
- **Without a controller**, pick "Keyboard and mouse" for Player 1 in F10 > Controller settings first. In a race the mouse's buttons then do what you have set for them.

Tested on Windows and on a Mac with Apple silicon, with the keyboard and a simulated gamepad. Not tried yet: a real gamepad, a real Wii Remote, a Mac with an Intel processor.

| The mouse in Luminous Redux | The mouse in CTGP Classic | A name typed on the computer's keyboard |
| :---: | :---: | :---: |
| ![Luminous Redux's Mii Creator as a Windows program: the mouse moves the game's white hand, which selects a face](docs/images/1.15.0/mouse-luminous.jpg) | ![CTGP Classic's main menu as a Windows program: the mouse moves the game's yellow arrow, which selects Single Player](docs/images/1.15.0/mouse-classic.jpg) | ![Luminous Redux's page for a Mii's name: Moonlight, typed on the computer's keyboard](docs/images/1.15.0/typing.jpg) |

### Enhanced Frame Interpolation

Mario Kart Wii takes 60 steps a second, and everything in it counts them: speed, boosts, items, ghosts, online races. More steps would be another game, so Enhanced Frame Interpolation draws more pictures instead: the whole scene once more for the moment each picture is seen at, with karts, wheels, characters, items, sparks, the track's moving parts and the HUD at their places in between.

![Enhanced Frame Interpolation in Settings > Packs](docs/images/packs-enhanced-frame-interpolation-2.jpg)

- It is off at first. Once a pack's native version is built, Settings > Packs has the choice for its next start: off, or **My monitor** for as many pictures as it shows. In the game, F10 > Graphics has more numbers, and **Delay**: the smoothest pictures are shown up to a step (17 ms) later, twice that with the packs' 30 FPS setting; the shorter delays show where things are about to be.
- A graphics card that can't keep up gets fewer pictures to draw, never fewer than the game's own, so that the game keeps its speed.
- WiiCompiled 0.9.14 can already draw up to five pictures between two steps, but wheels, effects, moving textures and the HUD stay at 60 there, and a monitor with a fixed rate shows them evenly only at a multiple of 60 Hz. The fork changes that in WiiCompiled's runtime and in [aurora](https://github.com/Renverse420/aurora-wiicompiled), the part of it that draws. patchzyy merged this into WiiCompiled itself on 2026-12-29.

### NVIDIA DLSS

On Windows with an NVIDIA RTX card, Settings > Packs has a switch for NVIDIA DLSS in the native version of both packs. Nobody else sees it, not even in the game's menu, and nothing changes for them. WiiCompiled itself has no DLSS: it is one of the fork's changes.

- NVIDIA's own files (`nvngx_dlss.dll`, `nvngx_dlssg.dll` and the license, 66 MB) are not in the launcher or its releases. When DLSS is switched on, the launcher downloads them from [NVIDIA's repository](https://github.com/NVIDIA/DLSS) at a pinned commit, checks their SHA-256 and keeps them in `Native\DLSS` (`NvidiaDlss.cs`). They are under NVIDIA's license, which the question before the download links to and which only an adult can accept. Switching DLSS off deletes them.
- DLSS is on from the next start of the game, with its "Quality" setting, or with "DLAA" for a player who had set the game's resolution to 4x or more: DLAA draws all of the window's pixels, "Quality" two thirds of its width and height. A player who had already picked another setting, or "Off", in the game keeps that. F10 in the game changes it and turns on DLSS frame generation, which needs an RTX 40 or 50 card and a screen with more than 60 Hz. It takes the place of Enhanced Frame Interpolation: NVIDIA's network guesses the pictures between two steps, instead of the game drawing them. While DLSS is on, the game's own Resolution setting has no effect. Without NVIDIA's files, or on a computer without such a card, the same program plays without DLSS.
- F10 also has the list of NVIDIA's models: the transformers M and L (DLSS 4.5), K and J (DLSS 4), and the older F and E, which NVIDIA is phasing out. It starts at "Automatic": M at DLAA, Quality and Balanced where DLSS frame generation can run (an RTX 40 card or newer, with Windows' hardware-accelerated GPU scheduling on), and NVIDIA's own choice everywhere else. In a race of this game M and L came closest to the same picture drawn at 8 times the resolution, in every setting. NVIDIA removed the models before E.

![NVIDIA's models in the game's settings (F10)](docs/images/dlss-models.jpg)

The launcher and the packs are not made or endorsed by NVIDIA. `LCL_DLSS_FOLDER` points the launcher at a folder with local copies of NVIDIA's files (still checked against the SHA-256).

## Credits

- [Wheel Wizard](https://github.com/TeamWheelWizard/WheelWizard) by Patchzy, WantToBeeMe and contributors: this launcher is a modified version of it ([more above](#based-on-wheel-wizard)).
- [WiiCompiled](https://github.com/patchzyy/Wiicompiled) by patchzyy: the native version of the packs is built with [our fork](https://github.com/Renverse420/Wiicompiled) of it. Its graphics come from [aurora](https://github.com/encounter/aurora) by Luke Street (encounter) and contributors, on top of Google's [Dawn](https://dawn.googlesource.com/dawn). WiiCompiled lists [everything else it uses](https://github.com/patchzyy/Wiicompiled/blob/main/THIRD-PARTY-NOTICES.md).
- [Dolphin](https://github.com/dolphin-emu/dolphin): the emulator the launcher sets up and starts.
- The [Retro Rewind Team](https://github.com/Retro-Rewind-Team) and [WiiLink](https://wfc.wiilink.ca): Retro WFC and its list of rooms.
- [GameBanana](https://gamebanana.com/games/5896) and everyone who shares mods there: the Mods page.
- [NVIDIA](https://github.com/NVIDIA/DLSS): DLSS.
- Erin: CTGP Classic's artwork.
- The packs have [a list of their own](https://github.com/Renverse420/CTGP-C-Luminous-Pulsar#credits).

What is known about the inside of the game, and what the changes to the native version are built on, comes from:

- The [Mario Kart Wii decompilation](https://github.com/riidefi/mkw) by riidefi and contributors, also in [snailspeed3's repository](https://github.com/snailspeed3/mkw).
- [mkw-structures](https://github.com/SeekyCt/mkw-structures) by SeekyCt (Seeky) and contributors.
- The community's [Ghidra project](https://drive.google.com/drive/folders/1I1VRfeut3NtPeddePutfAaZhduVdKhhc) of the game, which the MKW-SP team points to: names for its functions and structures.
- [Mario Kart Wii - Service Pack](https://github.com/mkw-sp/mkw-sp) by Pablo Stebler and the MKW-SP team, whose source shows how much of the game works.
- [Star's symbol map](https://mkwii.com/showthread.php?tid=922).
- The [Custom Mario Kart Wiiki](https://wiki.tockdom.com/wiki/Main_Page): the game's file formats and its network protocol.

## Building

```
dotnet build WheelWizard.sln
dotnet test WheelWizard.sln
```

On a Mac, `macos/build-app.sh arm64 <folder>` (or `x64`) builds the app and its disk image. The CI also starts both there and lets an older version update itself (`.github/workflows/mac.yml`).

For tests on one PC, `LCL_RELEASES_URL` points the launcher at another list of pack releases (GitHub's JSON format), `LCL_DC_ROOMS_URL` at another Direct Connection room list, `LCL_GAMEBANANA_URL` at another GameBanana, and `LCL_GITHUB_API_URL` at another server for its own updates.

## License

GNU General Public License v3.0, see [LICENSE](LICENSE). You are free to use, modify and distribute this software, provided any derivative works are also licensed under the GPL v3.0.

The native version's source code is not in this repository: it is in [our fork of WiiCompiled](https://github.com/Renverse420/Wiicompiled) (GPL-3.0) and [our fork of its renderer](https://github.com/Renverse420/aurora-wiicompiled) (MIT License).

CTGP Classic's scene, with the winged shell, is based on the screen Erin drew for the pack's Wii launcher. Icons from [Game Icons](https://game-icons.net/about.html) (Car Wheel and Flat Tire by Delapouite, CC BY 3.0). Fonts under the SIL Open Font License 1.1: Inter in the launcher, Roboto in the picture of the Mac disk image. The font with the game's symbols is CTMKF by Chadderz (2016), which comes with Wheel Wizard. [`make_fonts.py`](WheelWizard/Resources/Fonts/make_fonts.py) gave it its colors, took the characters out of Inter that stood at the symbols' numbers, and drew the game's timer digits for Inter.
