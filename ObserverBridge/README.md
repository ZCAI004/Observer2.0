# ObserverBridge

ObserverBridge serves the sibling `ObserverTracking` folder and forwards its validated HTTP updates to Unity over OSC/UDP.

## Install

Install Node.js LTS, open a terminal in this folder, and run:

```text
npm ci
```

`node_modules` is intentionally excluded from Git because it can be recreated from `package-lock.json`.

## Start

```text
npm start
```

Then open `http://127.0.0.1:3000` and allow camera access. Start the Unity scene before testing the Observer lifecycle.

## Default communication

- HTTP page and endpoint: `127.0.0.1:3000`
- HTTP endpoint: `POST /observer-update`
- Unity OSC destination: `127.0.0.1:7001`
- Bridge OSC local port: `57123`
- Unity OSC address: `/observer/update`

The ports and Unity IP can be overridden with `HTTP_PORT`, `UNITY_IP`, `UNITY_PORT`, and `LOCAL_OSC_PORT` environment variables.

The bridge expects presence, normalized horizontal position, normalized motion, and idle seconds. Invalid payloads receive HTTP status 400. During shutdown, the bridge sends one final “not present” update so Unity can return the Observer robot to the base.
