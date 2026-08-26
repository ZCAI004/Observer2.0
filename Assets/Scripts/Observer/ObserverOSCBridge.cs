using UnityEngine;
using extOSC;

/// <summary>
/// Receives the consolidated OSC observer message and forwards validated values to Unity gameplay.
/// </summary>
public class ObserverOSCBridge : MonoBehaviour
{
    [Header("OSC")]
    public OSCReceiver receiver;
    public string observerUpdateAddress = "/observer/update";

    [Header("Signal Timeout")]
    public float signalTimeout = 10f;

    [Header("Debug")]
    public bool logIncomingMessages = false;

    // Stores the time of the most recent valid OSC signal.
    // This is used to clear the observer signal if no new message arrives.
    private double lastSignalTime = -999d;

    // Tracks whether an observer signal is currently active.
    private bool signalWasActive = false;
    private double nextUpdateLogTime;
    private OSCBind updateBinding;

    private void Start()
    {
        // Try to find the OSCReceiver on the same GameObject
        // if it has not been assigned in the Inspector.
        if (receiver == null)
        {
            receiver = GetComponent<OSCReceiver>();
        }

        if (receiver == null)
        {
            Debug.LogError("ObserverOSCBridge: OSCReceiver is missing.");
            return;
        }

        if (string.IsNullOrWhiteSpace(observerUpdateAddress))
        {
            Debug.LogError("ObserverOSCBridge: OSC address is empty.");
            return;
        }

        updateBinding = receiver.Bind(observerUpdateAddress, OnReceiveObserverUpdate);

        if (logIncomingMessages)
            Debug.Log("ObserverOSCBridge: Bound to " + observerUpdateAddress);
    }

    private void Update()
    {
        if (ObserverSignalManager.Instance == null)
            return;

        // If no new OSC message is received for a short time,
        // clear the observer signal so the robots can return to normal behaviour.
        if (Time.unscaledTimeAsDouble - lastSignalTime > signalTimeout)
        {
            if (signalWasActive)
            {
                ObserverSignalManager.Instance.ClearObserverSignal();
                signalWasActive = false;

                if (logIncomingMessages)
                {
                    Debug.Log("ObserverOSCBridge: Signal timeout, observer signal cleared.");
                }
            }
        }
    }

    private void OnDestroy()
    {
        if (receiver == null) return;
        receiver.Unbind(updateBinding);
        updateBinding = null;
    }

    private void OnReceiveObserverUpdate(OSCMessage message)
    {
        if (ObserverSignalManager.Instance == null || message.Values == null || message.Values.Count < 4)
            return;

        // Protocol order: presence flag, normalized horizontal position, motion, idle seconds.
        bool isPresent = message.Values[0].IntValue != 0;
        float positionX = Mathf.Clamp01(message.Values[1].FloatValue);
        float motion = Mathf.Clamp01(message.Values[2].FloatValue);
        float idleTime = Mathf.Max(0f, message.Values[3].FloatValue);

        lastSignalTime = Time.unscaledTimeAsDouble;
        signalWasActive = isPresent;
        ObserverSignalManager.Instance.SetObserverInput(isPresent, positionX, motion, idleTime);

        if (logIncomingMessages && Time.unscaledTimeAsDouble >= nextUpdateLogTime)
        {
            Debug.Log($"Received /observer/update present={isPresent}, x={positionX:F2}, motion={motion:F2}, idle={idleTime:F1}");
            nextUpdateLogTime = Time.unscaledTimeAsDouble + 1d;
        }
    }

    private void OnValidate()
    {
        signalTimeout = Mathf.Max(0.01f, signalTimeout);
    }
}
