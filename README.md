# QuestFPV — Mixed Reality FPV Simulator for Meta Quest 3

<a href="https://www.youtube.com/watch?v=6AvNAXt_-AE" target="_blank">
  <img width="640" alt="QuestFPV demo" src="media/questfpv-demo.gif" />
</a>

https://www.youtube.com/watch?v=6AvNAXt_-AE

An FPV drone simulator and racer in mixed reality and virtual worlds. Line of sight, a borderless
screen and stereo FPV in one app — with a direct, Liftoff-style flight feel, Acro mode and real RC
transmitters.

## Installation

*Note: No developer mode, no online connection, no SideQuest and no boundary/play-area setup needed.*

1. Download the APK in the headset's browser, or copy it into the headset's **Download** folder: <https://github.com/Riegelknight/QuestFPV/releases/latest>
2. In **Download** tap the three dots (...) next to `QuestFPV-*.apk` → *Open with* → **Package installer**.
3. The game appears in your library under **Unknown Sources**.
4. On first launch the system asks once for spatial-data permission — used only for the live depth sensor.

To copy APKs and logs without developer mode, install **CX File Explorer** once from
<https://cxfileexplorer.com/>; the headset can stay offline (only multiplayer uses the network).

<img width="640" alt="5-inch drone" src="media/drone-5inch.jpg" />

## Views

One button on the right controller cycles **LOS → 2D screen → 3D screen → FPV**.

- **LOS** — passthrough or a virtual world, flown line of sight (12× giant in virtual worlds).
- **Screen** — borderless 2D or stereo feed of the drone camera, placed where you look.
- **FPV** — stereo from the drone camera with free head look and camera uptilt.

## Controls

No arm button: the quad goes live once the throttle has been at zero, and stays live until it crashes.

| Quest controller | |
|---|---|
| Left stick / right stick | throttle & yaw / pitch & roll |
| A / B | restart / switch view |
| Menu button | menu / pause · hold 2 s to quit |
| Y / X (hold) | camera up / down |
| Right trigger | shot (hold to charge a rocket) |
| Right stick click | recenter (virtual worlds: back to the start) |

In the virtual worlds, while not armed, the right stick (or the right hand-tracking pad) moves you: forward / back flies where you
look, left / right turns the world around you.

**Building tracks**

| Button | |
|---|---|
| Left trigger | place / delete gate (in flight: a gate around the quad, or delete the one it is in) |
| Right grip / left grip | grab gate / grab gate, kept upright |

**Combat & touchdown** (multiplayer)

| Button | |
|---|---|
| Right trigger | tap = fast shot (3–4 hits) · hold 2 s = slow rocket (one hit, breaks walls, can be shot down) |
| Left trigger (hold) | shoot a growing neon net · release once fully open = it hardens into a wall · released while still opening = cancelled |
| A | respawn any time (back after 3 s with full health) |

**Hand tracking:** thumb + middle finger = menu · thumb + index = place/grab a gate (unarmed) or
reset (armed) · pinch a held gate with the other hand = delete · both palms up for 0.5 s = recenter
the stick pads.

**Other input**, detected automatically: hand-tracking stick pads, Bluetooth gamepad and RC
transmitters over USB-C OTG or Bluetooth. Sticks are taught in eight short steps; every button and
switch is assignable, including the in-flight gate button. Gates added or removed in flight end the
run - nothing counts until the next reset; a finished course locks the button.

<img width="640" alt="Whoop drone" src="media/drone-whoop.jpg" />

## Race & Room

Gates are built right where you fly, in any world. Fly every gate, then back through the first, and
the lap becomes an endless course with a ghost of your best run. Tracks save and load from the menu
and remember their world.

In mixed reality the drone collides with your real room: the live depth sensor builds a voxel
room in 10 cm voxels — tables, ceilings and tunnels included, close-up detail kept when seen
again from afar — that pauses in FPV and is saved with a track. Without
a scan, an endless floor reaches the horizon.

## Multiplayer

Up to 12 players racing, 8 in combat and touchdown (4 v 4), peer to peer without any server; set your player name on the multiplayer page. On the same Wi-Fi games show up by themselves; over
the internet the host shares an IPv6 address (the router must let UDP 47777 in).
**Race:** the host shares the track that is open (in a room with its voxels); joiners download it and
keep it afterwards. Everyone flies with their own physics, the others fly along, best times at the side. **Combat:** everyone against everyone with shots, charged rockets and barrier walls (left trigger; a charged rocket breaks them) in the host's world (timed if its track is finished).
**Touchdown:** team red against team blue (newcomers join the smaller team), one flag in the middle of a virtual world, bring it into the other team's base (touchdown); the first team to 5 touchdowns wins and the flag is gone - host again for a new game. After every spawn you are untouchable and see-through for 2 s (shots pass through) but can already shoot. In combat the first to 10 kills wins. Once a game is won you can still shoot for fun, but it harms nobody else and no walls can be placed.

## Build

**Unity 6000.6.5f1** · URP · OpenXR (Meta) · minSdk/targetSdk 34 · ARM64 · IL2CPP

Start `BUILD_WAECHTER.bat` and write `push` to `_agent/build.request`; each build bumps the version
code and lands as `Builds/QuestFPV-fpvN.apk`. In the editor: **FPV › 1. Projekt einrichten** once,
then **FPV › 2. APK bauen**. Never press *Fix All* / *Apply All* in Meta XR Project Validation — it
rewrites the OpenXR and manifest settings this project relies on.

Targets 120 Hz. Passthrough, hand tracking and depth come from Unity's OpenXR Meta plug-in; room
collision uses the live environment-depth raycast, not the store-gated scene API. The debug log is
written to the headset's `Download` folder.

## Credits

Built with the help of an AI coding agent.

**Libraries** (Unity packages, under their own licenses; not part of this repository's code):
- Meta XR Core SDK, Meta MR Utility Kit and Unity OpenXR Meta – passthrough, depth sensor, hand tracking.
- Unity OpenXR, XR Hands, XR Interaction Toolkit, AR Foundation, Composition Layers, Input System, URP.
- TextMesh Pro with the Liberation Sans font (SIL Open Font License).

## License

**GPL-3.0** — see [`LICENSE`](LICENSE).
