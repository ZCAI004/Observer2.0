# Observer 2.0 code guide

The runtime code is divided by responsibility. Agent behaviour uses explicit state machines so one active state owns movement, animation, timers, and transitions at a time.

## Folders

- `Agents/Robots`
  - `WorkerBot`: harvesting, delivery, curiosity, battery-station repair, fighter maintenance, fleeing, charging, and self-repair.
  - `GuardBot`: patrol, observation, sleep/wake transitions, charging, combat, and self-repair.
  - `ObserverBot`: one viewer-driven avatar, contextual reactions, base entry, and return movement.
  - `ObserverBotManager`: Observer spawning, entry announcements, energy limits, recovery, and input-to-world coordinate mapping.
- `Agents/Flies`
  - `AlienFly`: harvesting, patrol, warning, attack, retreat, recovery, and lifetime handling.
  - `GiantFly`: colony resources, survival, roaming, and fly production.
- `Base`: shared base-door queue, resource storage, and the door-agent contract.
- `Observer`: OSC message validation and the shared immutable observer input sample.
- `Presentation`: world-space status UI, background framing/motion, and fighter flight presentation.
- `World`: regenerating resources, battery-station condition, and faction danger memory.

## Behaviour priority

The Worker and Guard evaluate critical conditions before their ordinary state update. Integrity recovery and unavailable charging can interrupt routine work or patrol. Sleep/wake and base-door transitions preserve pending high-priority actions so an animation does not erase the original request.

Observer presence influences behaviour without directly owning other agents. The OSC bridge normalizes external input, the signal manager publishes it, and the Observer manager translates it into a robot lifecycle. This separation keeps camera and MediaPipe implementation details outside the gameplay state machines.

## Reliability conventions

- Static instance and active-object registries reset when Unity reloads the subsystem.
- Inspector values are clamped in `OnValidate` where invalid values could break timers or movement.
- Shared base-door requests are queued and de-duplicated.
- Animation and maintenance waits include fallback timeouts where a missing event could otherwise lock the installation.
- Null references are re-acquired where scene objects may be created or replaced during a long session.

## AI-assisted development

AI support was used to adjust Worker, Guard, and Observer behaviour; improve the Unity state systems; help replace the earlier frame-difference pipeline with MediaPipe; and support final debugging. The full disclosure is in the project-root `AI_USE.md`.
