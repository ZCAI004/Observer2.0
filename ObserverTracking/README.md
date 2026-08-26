# ObserverTracking

This local web page uses MediaPipe Face Detector to convert webcam activity into Observer input for the Unity scene.

## Output values

- `present`: whether a stable face is currently detected.
- `positionX`: smoothed horizontal face position from `0.0` to `1.0`.
- `motion`: normalized movement derived from changes in face position and size.
- `idleTime`: seconds since meaningful motion was last detected.

The page posts these values to `/observer-update` at a controlled interval. `ObserverBridge` validates the payload and forwards it to Unity over OSC.

## Local dependencies

The MediaPipe JavaScript bundle, WASM runtimes, face model, and p5.js are stored under `libraries` and `assets`. Keeping these files local allows the installation to start without downloading model files during an exhibition.

Do not open `index.html` directly. Start `ObserverBridge` and visit `http://127.0.0.1:3000` so the page and API share the same origin.

Browser camera permission is required.
