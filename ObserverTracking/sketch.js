let video;
let cameraSourceWidth = 0;
let cameraSourceHeight = 0;

// Values sent to Unity through ObserverBridge.
let observerPresent = false;
let observerPositionX = 0.5;
let observerMotion = 0;
let observerIdleTime = 0;

// Face detection provides presence, position, motion, and idle time.
let faceDetector = null;
let faceDetectorReady = false;
let faceDetectorStatus = "Loading face detector...";
let lastFaceDetectionTime = 0;
let lastFaceSeenTime = 0;
let lastFaceCenterX = null;
let lastFaceCenterY = null;
let lastFaceSize = null;
let faceCandidateCount = 0;
let detectedFaceBox = null;

let lastSendTime = 0;
let lastMotionTime = 0;

const SEND_INTERVAL = 150;

// Face stability tuning. A face must be seen repeatedly before entering, but
// may disappear briefly without immediately removing the Observer.
const FACE_DETECTION_INTERVAL = 120;
const FACE_LOST_GRACE_DURATION = 1800;
const FACE_CANDIDATE_GAP = 500;
const FACE_CONFIRMATION_COUNT = 3;
// Ignore small detector jitter before converting face movement into motion.
const FACE_MOTION_DEAD_ZONE = 0.012;
const FACE_MOTION_FULL_SCALE = 0.08;
const POSITION_SMOOTHING = 0.25;
const MOTION_SMOOTHING = 0.3;
const SERVER_URL = "/observer-update";
const MEDIAPIPE_MODULE_URL =
  "./libraries/mediapipe/vision_bundle.js";
const MEDIAPIPE_WASM_URL =
  "./libraries/mediapipe/wasm";
const FACE_MODEL_URL =
  "./assets/blaze_face_short_range.tflite";

const VIDEO_W = 960;
const VIDEO_H = 540;
const MIRROR_WEBCAM = true;

function setup() {
  createCanvas(VIDEO_W, VIDEO_H);
  pixelDensity(1);

  video = createCapture(VIDEO);
  video.size(VIDEO_W, VIDEO_H);
  video.hide();

  textSize(16);

  initializeFaceDetector();
}

async function initializeFaceDetector() {
  try {
    // MediaPipe and its model are stored locally so the installation can run
    // without internet access during an exhibition.
    const visionTasks = await import(MEDIAPIPE_MODULE_URL);
    const vision = await visionTasks.FilesetResolver.forVisionTasks(
      MEDIAPIPE_WASM_URL
    );

    faceDetector = await visionTasks.FaceDetector.createFromOptions(vision, {
      baseOptions: {
        modelAssetPath: FACE_MODEL_URL
      },
      runningMode: "VIDEO",
      minDetectionConfidence: 0.55,
      minSuppressionThreshold: 0.3
    });

    faceDetectorReady = true;
    faceDetectorStatus = "Ready";
  } catch (error) {
    faceDetectorStatus = "Unavailable";
    console.error("Face detector failed to load:", error);
  }
}

function draw() {
  background(0);

  if (!video || !video.elt || video.elt.readyState < 2) {
    fill(255);
    text("Camera loading...", 20, 60);
    return;
  }

  syncCanvasToCameraAspect();

  if (MIRROR_WEBCAM) {
    push();
    translate(width, 0);
    scale(-1, 1);
    image(video, 0, 0, width, height);
    pop();
  } else {
    image(video, 0, 0, width, height);
  }

  updateFaceDetection();
  updateObserverPresence();
  observerIdleTime = observerPresent ? (millis() - lastMotionTime) / 1000 : 0;
  if (!observerPresent) observerMotion = 0;

  drawDetectedFace();
  drawDebugInfo();

  if (millis() - lastSendTime >= SEND_INTERVAL) {
    sendObserverUpdate();
    lastSendTime = millis();
  }
}

function syncCanvasToCameraAspect() {
  const sourceWidth = video.elt.videoWidth;
  const sourceHeight = video.elt.videoHeight;
  if (
    sourceWidth <= 0 ||
    sourceHeight <= 0 ||
    (sourceWidth === cameraSourceWidth && sourceHeight === cameraSourceHeight)
  ) {
    return;
  }

  cameraSourceWidth = sourceWidth;
  cameraSourceHeight = sourceHeight;

  // Keep a consistent page width while matching the webcam's real aspect
  // ratio, so 4:3 and 16:9 cameras are never stretched.
  const canvasHeight = round(VIDEO_W * sourceHeight / sourceWidth);
  resizeCanvas(VIDEO_W, canvasHeight);
}

function updateFaceDetection() {
  // Limit inference frequency so face detection does not run every draw frame.
  if (
    !faceDetectorReady ||
    !faceDetector ||
    !video ||
    !video.elt ||
    video.elt.readyState < 2 ||
    millis() - lastFaceDetectionTime < FACE_DETECTION_INTERVAL
  ) {
    return;
  }

  const detectionTime = performance.now();
  lastFaceDetectionTime = millis();

  try {
    const result = faceDetector.detectForVideo(video.elt, detectionTime);
    const trackedFace = selectTrackedFace(result.detections || []);
    processFaceDetection(trackedFace, lastFaceDetectionTime);
  } catch (error) {
    faceDetectorStatus = "Detection error";
    console.error("Face detection failed:", error);
  }
}

function selectTrackedFace(detections) {
  if (!detections || detections.length === 0) return null;

  const videoWidth = max(1, video.elt.videoWidth || VIDEO_W);
  let candidates = detections.filter((detection) => detection.boundingBox);
  if (candidates.length === 0) return null;

  // Prefer the currently tracked face when several people are visible.
  if (lastFaceCenterX !== null && millis() - lastFaceSeenTime <= FACE_LOST_GRACE_DURATION) {
    const nearby = candidates.filter((detection) => {
      const box = detection.boundingBox;
      const cameraX = (box.originX + box.width * 0.5) / videoWidth;
      const displayX = MIRROR_WEBCAM ? 1 - cameraX : cameraX;
      return abs(displayX - lastFaceCenterX) <= 0.25;
    });
    if (nearby.length > 0) candidates = nearby;
  }

  return candidates.reduce((largest, detection) => {
    if (!largest) return detection;
    const area = detection.boundingBox.width * detection.boundingBox.height;
    const largestArea = largest.boundingBox.width * largest.boundingBox.height;
    return area > largestArea ? detection : largest;
  }, null);
}

function processFaceDetection(detection, now) {
  if (!detection || !detection.boundingBox) {
    detectedFaceBox = null;
    observerMotion = lerp(observerMotion, 0, MOTION_SMOOTHING);
    if (!observerPresent && now - lastFaceSeenTime > FACE_CANDIDATE_GAP) {
      faceCandidateCount = 0;
      lastFaceCenterX = null;
      lastFaceCenterY = null;
      lastFaceSize = null;
    }
    return;
  }

  const videoWidth = max(1, video.elt.videoWidth || VIDEO_W);
  const videoHeight = max(1, video.elt.videoHeight || VIDEO_H);
  const box = detection.boundingBox;
  const cameraCenterX = (box.originX + box.width * 0.5) / videoWidth;
  const faceCenterY = constrain(
    (box.originY + box.height * 0.5) / videoHeight,
    0,
    1
  );
  const faceSize = sqrt(
    (box.width / videoWidth) * (box.height / videoHeight)
  );
  // Convert the camera coordinate to the mirrored coordinate shown onscreen.
  const displayCenterX = constrain(
    MIRROR_WEBCAM ? 1 - cameraCenterX : cameraCenterX,
    0,
    1
  );

  if (now - lastFaceSeenTime > FACE_CANDIDATE_GAP) {
    faceCandidateCount = 0;
    lastFaceCenterX = null;
    lastFaceCenterY = null;
    lastFaceSize = null;
  }

  faceCandidateCount++;
  lastFaceSeenTime = now;
  faceDetectorStatus = "Face detected";

  if (
    lastFaceCenterX !== null &&
    lastFaceCenterY !== null &&
    lastFaceSize !== null
  ) {
    // Head movement, vertical movement, and moving closer/farther from the
    // camera all contribute to a single normalized motion value.
    const positionMovement = dist(
      displayCenterX,
      faceCenterY,
      lastFaceCenterX,
      lastFaceCenterY
    );
    const sizeMovement = abs(faceSize - lastFaceSize);
    const meaningfulMovement = max(
      0,
      positionMovement + sizeMovement * 0.5 - FACE_MOTION_DEAD_ZONE
    );
    const rawFaceMotion = constrain(
      meaningfulMovement / FACE_MOTION_FULL_SCALE,
      0,
      1
    );

    observerMotion = lerp(
      observerMotion,
      rawFaceMotion,
      MOTION_SMOOTHING
    );

    if (meaningfulMovement > 0) {
      lastMotionTime = now;
    }
  } else {
    observerMotion = 0;
  }

  observerPositionX = lerp(
    observerPositionX,
    displayCenterX,
    POSITION_SMOOTHING
  );
  lastFaceCenterX = displayCenterX;
  lastFaceCenterY = faceCenterY;
  lastFaceSize = faceSize;

  detectedFaceBox = {
    x: MIRROR_WEBCAM
      ? videoWidth - box.originX - box.width
      : box.originX,
    y: box.originY,
    width: box.width,
    height: box.height,
    videoWidth,
    videoHeight
  };
}

function updateObserverPresence() {
  const now = millis();

  if (faceDetectorReady) {
    const faceRecentlySeen =
      lastFaceSeenTime > 0 && now - lastFaceSeenTime <= FACE_LOST_GRACE_DURATION;
    const faceConfirmed = faceCandidateCount >= FACE_CONFIRMATION_COUNT;
    const wasPresent = observerPresent;

    // Keep an already confirmed Observer through short detection gaps.
    observerPresent = faceRecentlySeen && (wasPresent || faceConfirmed);

    if (observerPresent && !wasPresent) {
      lastMotionTime = now;
    } else if (!faceRecentlySeen) {
      faceCandidateCount = 0;
      lastFaceCenterX = null;
      lastFaceCenterY = null;
      lastFaceSize = null;
      detectedFaceBox = null;
      faceDetectorStatus = "No face";
    }
    return;
  }

  observerPresent = false;
}

function drawDetectedFace() {
  if (!detectedFaceBox || millis() - lastFaceSeenTime > FACE_DETECTION_INTERVAL * 3) {
    return;
  }

  const scaleX = width / detectedFaceBox.videoWidth;
  const scaleY = height / detectedFaceBox.videoHeight;
  noFill();
  stroke(80, 255, 140);
  strokeWeight(3);
  rect(
    detectedFaceBox.x * scaleX,
    detectedFaceBox.y * scaleY,
    detectedFaceBox.width * scaleX,
    detectedFaceBox.height * scaleY
  );
}

function drawDebugInfo() {
  noStroke();
  fill(0, 190);
  rect(10, 10, 410, 155);

  fill(255);
  text("Present: " + observerPresent, 20, 50);
  text("Position X: " + observerPositionX.toFixed(2), 20, 75);
  text("Motion: " + observerMotion.toFixed(2), 20, 100);
  text("Idle: " + observerIdleTime.toFixed(1) + "s", 20, 125);
  text("Face detector: " + faceDetectorStatus, 20, 150);
}

function sendObserverUpdate() {
  // ObserverBridge validates these four values, then forwards them to Unity
  // as the /observer/update OSC message.
  fetch(SERVER_URL, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({
      present: observerPresent ? 1 : 0,
      positionX: constrain(observerPositionX, 0, 1),
      motion: constrain(observerMotion, 0, 1),
      idleTime: max(0, observerIdleTime)
    })
  })
    .then((response) => {
      if (!response.ok) throw new Error("Bridge returned HTTP " + response.status);
      return response.json();
    })
    .catch((error) => console.error("Send failed:", error));
}
