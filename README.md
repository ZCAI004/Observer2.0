# Observer 2.0

Observer 2.0 is a Unity 2D simulation about a small robot and alien-insect ecosystem. Worker and Guard robots gather resources, maintain the base, patrol the field, and react to threats. A camera-detected viewer is represented in the scene by an Observer robot whose position and activity affect the surrounding agents.

## Project information

- Author: Zijun Cai
- Original project date: April 2026
- Unity version: 6000.3.13f1
- Render pipeline: Universal Render Pipeline 2D
- Main scene: `Assets/Scenes/SampleScene.unity`
- OSC package: extOSC (`com.iam1337.extosc`)

## Opening the project

1. Install Unity 6000.3.13f1, preferably through Unity Hub.
2. Add this folder as a Unity project and open it with that editor version.
3. Allow Unity Package Manager to restore the packages in `Packages/manifest.json`.
4. Open `Assets/Scenes/SampleScene.unity` and enter Play mode.

The scene can run without a camera feed, but no Observer robot will appear until valid OSC input is received.

## Observer input pipeline

The complete installation uses the following data path:

`Camera -> ObserverTracking (MediaPipe) -> ObserverBridge -> OSC /observer/update -> Unity`

The consolidated OSC message contains four ordered values:

1. Presence (`0` or `1`)
2. Normalized horizontal position (`0.0` to `1.0`)
3. Normalized motion (`0.0` to `1.0`)
4. Idle time in seconds

Unity listens through `ObserverOSCBridge`, stores the latest sample in `ObserverSignalManager`, and lets `ObserverBotManager` control the in-world Observer lifecycle.

The tracking page and bridge are included in this repository. Start `ObserverBridge` before opening `http://127.0.0.1:3000`; it serves the tracking page and forwards validated observer data to Unity.

## Project structure

- `Assets/Scenes`: the playable scene.
- `Assets/Scripts`: gameplay, observer input, world simulation, and presentation code. See `Assets/Scripts/README.md`.
- `Assets/Prefab`: Observer and fly prefabs.
- `Assets/Animation`: animator controllers and animation clips.
- `Assets/Sprites`: robot, insect, environment, resource, and UI artwork.
- `Packages`: reproducible Unity package declarations.
- `ProjectSettings`: Unity project and build settings.
- `ObserverTracking`: local MediaPipe face tracking page and bundled runtime/model files.
- `ObserverBridge`: Node.js HTTP server and OSC forwarding service.

## Documentation

- `AI_USE.md`: transparent record of AI-assisted development.
- `CREDITS.md`: third-party asset attribution.
- `Assets/Scripts/README.md`: code architecture and state-system overview.
- `ObserverTracking/README.md`: camera tracking design and local assets.
- `ObserverBridge/README.md`: installation, startup, ports, and message protocol.

## Submission checklist

- Include `Assets`, `Packages`, and `ProjectSettings` in the Unity submission.
- Include this README, `AI_USE.md`, `CREDITS.md`, and any required assessment material.
- Include `ObserverTracking` and `ObserverBridge`, but do not commit `ObserverBridge/node_modules`.
- Open `SampleScene` once and confirm there are no missing scripts or package errors.
- Test the OSC timeout by stopping the bridge and confirming that the Observer returns to the base.
- Generated folders such as `Library`, `Temp`, `Logs`, `obj`, and `UserSettings` are machine-specific and are not required to reconstruct the Unity project.

## Attribution and AI disclosure

Robot and alien-insect visual assets are credited to Penusbmic on itch.io. See `CREDITS.md` for the formal credit and `AI_USE.md` for the AI-use statement.
