using System;
using UnityEngine;

/// <summary>
/// Owns the latest normalized observer sample and publishes changes to interested systems.
/// </summary>
public class ObserverSignalManager : MonoBehaviour
{
    public event Action<ObserverInputState> InputChanged;

    public readonly struct ObserverInputState
    {
        public readonly bool IsPresent;
        public readonly float PositionX;
        public readonly float Motion;
        public readonly float IdleTime;

        public ObserverInputState(bool isPresent, float positionX, float motion, float idleTime)
        {
            IsPresent = isPresent;
            PositionX = Mathf.Clamp01(positionX);
            Motion = Mathf.Clamp01(motion);
            IdleTime = Mathf.Max(0f, idleTime);
        }
    }

    // Singleton instance.
    // Other scripts can use ObserverSignalManager.Instance
    // to read or update the current observer signal.
    public static ObserverSignalManager Instance { get; private set; }

    [Header("Observer Signal")]
    public bool hasObserverSignal = false;
    public ObserverInputState CurrentInput { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetInstance()
    {
        Instance = null;
    }

    private void Awake()
    {
        // Make sure there is only one ObserverSignalManager in the scene.
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
        }
    }

    private void OnDestroy()
    {
        // Clear the singleton reference if this object is destroyed.
        if (Instance == this)
        {
            Instance = null;
        }
    }

    public void SetObserverInput(bool isPresent, float positionX, float motion, float idleTime)
    {
        // Constructing the immutable sample clamps every producer to the same valid ranges.
        CurrentInput = new ObserverInputState(isPresent, positionX, motion, idleTime);
        hasObserverSignal = isPresent;

        InputChanged?.Invoke(CurrentInput);
    }

    public void ClearObserverSignal()
    {
        SetObserverInput(false, CurrentInput.PositionX, 0f, 0f);
    }
}
