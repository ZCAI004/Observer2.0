# AI Use Disclosure

AI tools were used as development support for Observer 2.0 in the following areas:

- Adjusting the behaviour logic of the Worker, Guard, and Observer robots.
- Improving the Unity state systems, including behaviour priorities, transitions, and recovery paths.
- Revising the original frame-difference approach and ultimately changing the camera-tracking pipeline to use MediaPipe.
- Supporting the final debugging pass, including checks for stuck states, missing references, timeouts, and long-running installation behaviour.

AI assistance was used to suggest, explain, review, and debug implementation changes. The project author selected the final design, integrated the changes, configured the Unity scene and assets, and remains responsible for testing and the submitted result.

The MediaPipe detector is stored in `ObserverTracking`, and the local HTTP/OSC bridge is stored in `ObserverBridge`. Unity receives their processed observer data through the `/observer/update` OSC message.
