# Udon Camera System

A standalone **security-camera viewer** for **VRChat worlds**, built with UdonSharp. One in-world screen can show any number of camera feeds, with a button per feed, a field-of-view slider, resolution presets, auto-panning cameras with optional camera-body meshes, a hold-to-move arrow pad for manual control, optional world-wide sync, and an optional "see through any player's eyes" mode.

It is **independent of any other script**: you only need these three files.

---

## Features

- **Multiple feeds, one screen.** Numbered buttons (1, 2, 3 …), up to 16. Give a feed a name and its button shows the name instead.
- **Auto-pan.** Each camera sweeps left and right with a configurable angle, speed and pause at each end.
- **Real camera bodies (optional).** A **pan mesh** turns left and right, a **tilt mesh** tips up and down. Leave both empty for an invisible camera. Put one object in both fields for a single-piece camera.
- **Manual control.** An arrow pad with a round recentre button in the middle. **Hold** an arrow to keep moving, let go to stop. A mode button switches between the automatic sweep and manual aim.
- **Sync Movement checkbox (per feed).** On: every player sees the camera and its meshes move together, including anything anyone does with the arrow pad. Off: everything is local.
- **Resolution presets.** Step through six sizes from 256×144 to 1280×720 with the **-** / **+** buttons.
- **FOV slider** (20–120°) for the feed you are watching.
- **Power button.** Switch the whole viewer off (no rendering at all) and back on, with a **Start Powered** option.
- **Cheap to run.** Only the camera being watched renders, and only while you are within a set distance of the screen.
- **See through a player's eyes (opt-in).** Tick one checkbox to add a scrolling dropdown of everyone in the instance and watch through their eyes.

---

## Requirements

- VRChat Worlds SDK 3.x with **UdonSharp** (via the VRChat Creator Companion).
- Unity version required by your SDK (2022.3 for current SDKs).

## Files

| File | Where it goes | Purpose |
|---|---|---|
| `UdonCameraSystem.cs` | anywhere in `Assets/` | The viewer: feed switching, resolution, FOV, power, player view, arrow-pad handling |
| `UdonCameraFeed.cs` | anywhere in `Assets/` | One per camera: name, FOV, auto-pan, manual limits, sync, camera-body meshes |
| `UdonCameraBuilder.cs` | `Assets/Editor/` | Editor tool: builds the screen UI and one button per feed |

---

## Installation

1. Copy the three files into your world project (the builder **must** be in an `Editor` folder).
2. Create a **program asset** for `UdonCameraSystem` and one for `UdonCameraFeed`: in the Project window use **Create → VRChat → Udon → Udon C# Program Asset**, name it after the script, and drag the script into its *Source Csharp Script* field. Wait for the Console to finish compiling.
3. Run **Tools → Udon Camera System → Create Camera System**. This creates the viewer, a set of resolution textures in `Assets/UdonCameraSystem/`, and a hidden player-eyes camera.
4. Move the **`ViewerCanvas`** child (the screen) where you want it.
5. Place your cameras in the world, select them, and run **Tools → Udon Camera System → Add Selected Cameras As Feeds**. This adds a `UdonCameraFeed` to each, makes the camera safe, and builds one button per feed.
6. Select each camera and set its name, pan, meshes and sync options on the **Udon Camera Feed** component.
7. Build & Test.

### Menu items (Tools → Udon Camera System)

| Item | What it does |
|---|---|
| **Create Camera System** | Creates the viewer object, screen UI, resolution textures and the player-eyes camera |
| **Add Selected Cameras As Feeds** | Turns the selected Cameras into feeds (adding the feed component if needed) and builds their buttons |
| **Rebuild Viewer UI** | Re-lays out the buttons after you remove feeds. Keeps the screen where you put it |

Renaming a feed does not need a rebuild; button labels are set from the feed names when the world starts. Adding or removing feeds does.

> **Feed cameras are made safe automatically.** A feed camera always has a texture to draw into and starts switched off, so it can never take over a player's view. If you add cameras by hand, do the same.

---

## Using the screen

| Control | What it does |
|---|---|
| Numbered / named buttons | Switch to that feed |
| **ON / OFF** (top right) | Turn the whole viewer off or on. Choosing a feed turns it back on |
| FOV slider | Zoom the current camera (lower = zoomed in) |
| **-** / **+** | Resolution preset down / up (the current size is shown between them) |
| Arrow pad | **Hold** an arrow to pan or tilt, release to stop. A quick tap nudges a little |
| Round centre button | Point the camera straight ahead |
| **MODE: AUTO / MANUAL** | Hand the camera back to its automatic sweep, or take manual control. Pressing an arrow takes manual control automatically |
| Player dropdown | (Only if **Allow Player View** is ticked) Pick a player to see through their eyes; press a feed button to go back |

The status text shows the current pan and tilt in degrees, or "Automatic sweep".

---

## Configuring a feed (`UdonCameraFeed`)

**Feed**

| Field | Default | Meaning |
|---|---|---|
| Feed Name | empty | Shown on the button. Empty = just the number |
| Feed Camera | | The camera (found automatically on the same object) |
| Default Fov | 70 | Starting field of view |

**Sync**

| Field | Default | Meaning |
|---|---|---|
| Sync Movement | off | On: all players see the same movement. The sweep follows VRChat's server clock and manual movement is shared with everyone. Off: everything is local |
| Allow Manual Control | on | Off: hides the arrow pad for this feed; it only sweeps by itself |

**Auto pan**

| Field | Default | Meaning |
|---|---|---|
| Auto Pan | on | Sweep left and right |
| Pan Angle | 45 | Degrees each side of the starting direction |
| Pan Speed | 15 | Degrees per second |
| End Pause | 1.5 | Seconds to wait at each end |
| Phase Seconds | 0 | Offset the sweep so several cameras aren't in lockstep |
| Invert Pan | off | Start on the other side and swing the other way first |

**Manual control limits**

| Field | Default |
|---|---|
| Manual Pan Limit | 90° each side |
| Tilt Up Limit | 30° |
| Tilt Down Limit | 45° |

**Optional camera body**

| Field | Meaning |
|---|---|
| Pan Mesh | Turns left and right with the camera (the swivel base) |
| Tilt Mesh | Tips up and down (the camera head). Make it a **child of the pan mesh** so it also turns with it |
| Pan Mesh Axis | Axis the pan mesh turns about, in its parent's space. Default up (0,1,0) |
| Tilt Mesh Axis | Axis the tilt mesh tips about, in its own space. Default right (1,0,0) |
| Invert Mesh Pan / Tilt | Tick if your model turns the wrong way |

Leave both mesh fields empty for an invisible camera. Put the **same object** in both fields for a single-piece camera. Keep the camera itself and the meshes as separate objects: don't make a mesh a child of the camera or the other way round.

Positive tilt means **up** for both the camera and the meshes.

### Which end does the pan start on?

The sweep is a function of a clock. With **Sync Movement off** it uses a local clock that starts at zero when you load in, so every player's camera starts at the same end, exactly like testing in the editor. With **Sync Movement on** it uses the shared server clock, so everyone sees the same thing, but the sweep can be at either end (and heading either way) when you arrive, because the clock has been running since the instance started. Use **Invert Pan** to flip the start side.

---

## Viewer settings (`UdonCameraSystem`)

| Field | Default | Meaning |
|---|---|---|
| Feeds | | The feeds on the screen (filled in by the builder) |
| Default Feed | 0 | Which feed shows first |
| Active Range | 15 m | Only render while you're this close to the screen. 0 = always |
| Resolution Textures / Default Resolution | 6 presets / index 2 (512×288) | The sizes the **-** / **+** buttons step through |
| Min / Max Fov | 20 / 120 | Range of the FOV slider |
| Start Powered | on | Whether the viewer starts switched on |
| Manual Pan Speed / Tilt Speed | 40 / 30 °/s | Arrow-pad speed while held |
| Allow Player View | **off** | Enables the see-through-a-player's-eyes dropdown |
| Player Camera / Player Camera Fov | | The camera used for player view; FOV 80 |

Resolution presets: 256×144, 384×216, **512×288**, 768×432, 1024×576, 1280×720.

---

## See through a player's eyes

Off by default. Tick **Allow Player View** on the viewer and a **See through a player's eyes** dropdown appears, listing everyone in the instance (join order, scrollable, up to 40). Picking a player puts a camera at their head position; press a feed button to go back. If they leave, the viewer returns to a normal feed. FOV still works; pan and tilt are hidden because you can't aim someone's head.

This lets players look through other players' eyes, so consider whether that suits your world and tell people if you enable it.

---

## Multiplayer and performance notes

- The viewer itself is local: each player's screen shows their own selection, resolution and FOV.
- Only the camera being watched renders, and only within **Active Range**. Switching the viewer **OFF** stops rendering entirely.
- Higher resolution presets cost more; the default 512×288 is a sensible balance.
- With **Sync Movement** on, anyone using the viewer can aim that camera for the whole instance. Use **Allow Manual Control** to lock feeds that should only sweep by themselves.

---

## Troubleshooting

| Problem | Likely cause |
|---|---|
| "program source reference is not valid" | Missing program asset for `UdonCameraSystem` or `UdonCameraFeed` |
| Screen stays blank | No feed assigned, the viewer is OFF, or you're further than **Active Range** |
| A feed camera is drawing to the player's own screen | The camera was added by hand: give it a target texture and switch it off, or re-run **Add Selected Cameras As Feeds** |
| Buttons are missing for new feeds | Run **Rebuild Viewer UI** |
| Pan goes the "wrong" way | Tick **Invert Pan** (camera) or **Invert Mesh Pan** (model). Check **Sync Movement** if the start end differs from the editor |
| Mesh turns about the wrong axis | Change **Pan Mesh Axis** / **Tilt Mesh Axis** to match your model |
| Camera and mesh don't line up | Keep them as separate objects and pivot both on the same point |
| Arrows don't keep moving when held | Hold detection uses pointer-down / pointer-up events on the arrow buttons; make sure the screen has a VRC UI Shape collider and the arrow buttons still have their Event Trigger |

## Limitations

- One feed is shown at a time (a multi-feed grid would render every visible feed every frame).
- Up to 16 feed buttons; the rest are ignored.
- Video only, no audio.
- Viewer settings (selection, resolution, FOV) are not saved between visits.

---

## License

MIT License

Copyright (c) 2026 kershvrc

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.