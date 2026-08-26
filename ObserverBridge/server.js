const express = require("express");
const osc = require("osc");
const path = require("path");

const app = express();
app.use(express.json());

// ObserverTracking and ObserverBridge are sibling folders. Serving the tracking
// page here removes the need for a second web server and keeps HTTP on one origin.
const TRACKING_DIRECTORY = path.resolve(__dirname, "..", "ObserverTracking");
app.use(express.static(TRACKING_DIRECTORY));

const HTTP_PORT = Number(process.env.HTTP_PORT || 3000);

// All parts run on the same computer, so OSC stays on the loopback interface.
const UNITY_IP = process.env.UNITY_IP || "127.0.0.1";
const UNITY_PORT = Number(process.env.UNITY_PORT || 7001);
const LOCAL_OSC_PORT = Number(process.env.LOCAL_OSC_PORT || 57123);
let lastForwardedState = null;

const udpPort = new osc.UDPPort({
  localAddress: "0.0.0.0",
  localPort: LOCAL_OSC_PORT,
  remoteAddress: UNITY_IP,
  remotePort: UNITY_PORT
});

udpPort.on("ready", () => {
  console.log(`OSC bridge ready -> ${UNITY_IP}:${UNITY_PORT}`);
});

udpPort.on("error", (err) => {
  console.error("OSC error:", err);
});

udpPort.open();

app.post("/observer-update", (req, res) => {
  const present = Number(req.body?.present);
  const positionX = Number(req.body?.positionX);
  const motion = Number(req.body?.motion);
  const idleTime = Number(req.body?.idleTime);

  const valid =
    (present === 0 || present === 1) &&
    Number.isFinite(positionX) && positionX >= 0 && positionX <= 1 &&
    Number.isFinite(motion) && motion >= 0 && motion <= 1 &&
    Number.isFinite(idleTime) && idleTime >= 0;

  if (!valid) {
    return res.status(400).json({
      ok: false,
      error: "expected present(0/1), positionX(0..1), motion(0..1), idleTime(>=0)"
    });
  }

  udpPort.send({
    address: "/observer/update",
    args: [
      { type: "i", value: present },
      { type: "f", value: positionX },
      { type: "f", value: motion },
      { type: "f", value: idleTime }
    ]
  });

  if (
    !lastForwardedState ||
    present !== lastForwardedState.present ||
    Math.abs(positionX - lastForwardedState.positionX) >= 0.1
  ) {
    console.log(
      `Forwarded /observer/update present=${present} x=${positionX.toFixed(2)} motion=${motion.toFixed(2)} idle=${idleTime.toFixed(1)}`
    );
    lastForwardedState = { present, positionX };
  }

  res.json({ ok: true, present, positionX, motion, idleTime });
});

app.listen(HTTP_PORT, "127.0.0.1", () => {
  console.log(`Observer tracking + HTTP bridge ready at http://127.0.0.1:${HTTP_PORT}`);
});

function shutdown() {
  // Explicitly clear the Observer before the bridge closes.
  if (udpPort.socket) {
    udpPort.send({
      address: "/observer/update",
      args: [
        { type: "i", value: 0 },
        { type: "f", value: 0.5 },
        { type: "f", value: 0 },
        { type: "f", value: 0 }
      ]
    });
  }

  setTimeout(() => {
    udpPort.close();
    process.exit(0);
  }, 50);
}

process.on("SIGINT", shutdown);
process.on("SIGTERM", shutdown);
